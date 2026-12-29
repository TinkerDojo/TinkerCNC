using System.Net;
using TinkerCNC.Host.Together;
using TinkerCNC.Localization;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>Who is here: the user while a dashboard is open, and one AI at a time.</summary>
public sealed class PresenceTests
{
    private static readonly Actor Claude = new("ai-1", "Claude Code", true);
    private static readonly Actor Other = new("ai-2", "Another AI", true);

    [Fact]
    public void TheFirstAiTakesTheSeatAndASecondIsToldWhoHasIt()
    {
        var presence = new Presence();

        presence.Touch(Claude);
        var refused = Assert.Throws<NotAllowedException>(() => presence.Touch(Other));

        Assert.Equal(Claude.Id, presence.Seat?.Id);
        Assert.Contains("Claude Code is working in TinkerCNC", refused.Message);
        Assert.Contains("one AI at a time", refused.Message);
    }

    [Fact]
    public void AnAiThatWasSentAwayComesBackOnlyOnPurpose()
    {
        var presence = new Presence();
        var left = new List<string>();
        presence.Left += left.Add;
        presence.Touch(Claude);

        Assert.True(presence.SendAway(Claude.Id));
        var refused = Assert.Throws<NotAllowedException>(() => presence.Touch(Claude));
        presence.Touch(Other); // the seat is free at once

        Assert.Equal([Claude.Id], left);
        Assert.Contains("sent you away", refused.Message);
        Assert.Contains("join_dashboard", refused.Message);
        Assert.Throws<NotAllowedException>(() => presence.Return(Claude)); // not while another AI works
        presence.Leave(Other.Id);
        Assert.Equal(Claude.Id, presence.Return(Claude).Id);
    }

    [Fact]
    public async Task TheUserIsHereWhileADashboardIsOpenAndAMomentLonger()
    {
        var presence = new Presence { WindowGrace = TimeSpan.FromMilliseconds(60) };

        var dashboard = presence.Window();
        Assert.Equal(1, presence.Windows);
        Assert.Contains(presence.Participants, p => p.Id == Actor.User.Id);

        dashboard.Dispose();
        Assert.Equal(0, presence.Windows);
        await WaitFor(() => presence.Participants.Count == 0);
    }

    [Fact]
    public void WhatSomebodySaidStandsAgainstWhatTheirToolsNote()
    {
        var presence = new Presence();

        presence.Say(Claude, new Activity(Text.Plain("Checking the program"), "10.0.0.7:2222"));
        var noted = presence.Note(Claude, new Activity(Text.Plain("Reading the queue")));
        var did = presence.Did(Claude, new Activity(Text.Plain("Add to queue")));

        Assert.Equal("Checking the program", noted.Doing?.Text.ToString());
        Assert.Equal("Add to queue", did.Doing?.Text.ToString());
        Assert.Equal("10.0.0.7:2222", did.Doing?.Machine); // where it works stays until it names another place
    }

    internal static async Task WaitFor(Func<bool> holds)
    {
        for (var i = 0; i < 200 && !holds(); i++) await Task.Delay(25);
        Assert.True(holds(), "It did not happen in five seconds.");
    }
}

/// <summary>Steps that are the user's: an AI's call waits for the click in the dashboard.</summary>
public sealed class ApprovalTests
{
    private static readonly Actor Claude = new("ai-1", "Claude Code", true);
    private static readonly Text Home = Text.Plain("Home all axes");

    [Fact]
    public async Task TheUsersOwnStepPassesAtOnce()
    {
        var approvals = new Approvals(new Presence());

        await approvals.RequireAsync(Actor.User, Home);

        Assert.Empty(approvals.Open);
    }

    [Fact]
    public async Task AnAiIsRefusedAtOnceWhenNoDashboardIsOpen()
    {
        var approvals = new Approvals(new Presence());

        var refused = await Assert.ThrowsAsync<NotAllowedException>(() => approvals.RequireAsync(Claude, Home));

        Assert.Contains("needs the user's click, but no TinkerCNC dashboard is open", refused.Message);
        Assert.Empty(approvals.Open);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAiWaitsForTheUsersAnswer(bool allow)
    {
        var presence = new Presence();
        using var dashboard = presence.Window();
        var approvals = new Approvals(presence);

        var asking = approvals.RequireAsync(Claude, Home, forGood: true, wording: [Text.Plain("The head moves.")], machine: "10.0.0.7:2222");
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        var question = approvals.Open.Single();
        Assert.False(asking.IsCompleted);
        Assert.Equal(("Claude Code", "Home all axes", "10.0.0.7:2222", true), (question.Actor, question.What.ToString(), question.Machine, question.ForGood));

        Assert.True(approvals.Answer(question.Id, allow));

        if (allow) await asking;
        else Assert.Contains("The user declined: Home all axes", (await Assert.ThrowsAsync<NotAllowedException>(() => asking)).Message);
        Assert.Empty(approvals.Open);
        Assert.False(approvals.Answer(question.Id, true)); // answered once
    }

    [Fact]
    public async Task TheQuestionIsTakenBackWhenTheAiLeavesOrCancels()
    {
        var presence = new Presence();
        using var dashboard = presence.Window();
        var approvals = new Approvals(presence);
        presence.Left += approvals.Withdraw;
        presence.Touch(Claude);

        var asking = approvals.RequireAsync(Claude, Home);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        presence.SendAway(Claude.Id);
        Assert.Contains("you are no longer here", (await Assert.ThrowsAsync<NotAllowedException>(() => asking)).Message);

        using var stop = new CancellationTokenSource();
        var cancelled = approvals.RequireAsync(new Actor("ai-2", "Another AI", true), Home, stop.Token);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Empty(approvals.Open);
    }

    [Fact]
    public async Task AQuestionNobodyCanSeeAnyMoreIsGivenUp()
    {
        var presence = new Presence();
        var dashboard = presence.Window();
        var approvals = new Approvals(presence) { WindowGrace = TimeSpan.FromMilliseconds(120) };

        var asking = approvals.RequireAsync(Claude, Home);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        dashboard.Dispose();

        var refused = await Assert.ThrowsAsync<NotAllowedException>(() => asking);
        Assert.Contains("the TinkerCNC dashboard was closed before the user answered", refused.Message);
    }
}

/// <summary>The MCP server as a program meets it: over HTTP, with a session for each client.</summary>
public sealed class McpServerTests
{
    [Fact]
    public async Task AClientIsGreetedWithWhatTheAppIsAndFindsTheTools()
    {
        await using var app = McpTestApp.Start();
        var client = await app.ConnectAsync("claude-code");

        var tools = (await client.AskAsync("tools/list")).GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

        Assert.Contains("TinkerCNC is the dashboard of desktop CNC machines", client.Greeting);
        Assert.Contains("Start with get_briefing", client.Greeting);
        Assert.Equal(ToolRunner.Names.Order(), tools.Keys.Order());
        Assert.True(tools["get_machine"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.False(tools["home_machine"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.EndsWith(UserStepAttribute.Note, tools["home_machine"].GetProperty("description").GetString());
        Assert.Equal("The machine, by address (192.168.1.50:2222) or name.", tools["get_machine"].GetProperty("inputSchema").GetProperty("properties").GetProperty("machine").GetProperty("description").GetString());
    }

    [Fact]
    public async Task EachClientIsOneAiNamedAsItNamesItselfAndOnlyOneWorksAtATime()
    {
        await using var app = McpTestApp.Start();
        var claude = await app.ConnectAsync("claude-code");
        var other = await app.ConnectAsync("other-tool", "Another AI");

        var here = await claude.CallAsync("get_presence");
        var refused = await other.CallAsync("get_status");

        Assert.False(here.IsError);
        Assert.Contains("\"you\":\"Claude Code\"", here.Text);
        Assert.True(refused.IsError);
        Assert.Contains("Claude Code is working in TinkerCNC", refused.Text);
        Assert.Null(refused.News); // one that was refused is told nothing about the machines

        // A client that is done says so, and the seat is free at once.
        Assert.Equal(HttpStatusCode.OK, await claude.EndAsync());
        Assert.False((await other.CallAsync("get_status")).IsError);
    }

    [Fact]
    public async Task AnAiHearsWithItsNextAnswerWhatTheUserDidMeanwhile()
    {
        await using var app = McpTestApp.Start();
        var claude = await app.ConnectAsync("claude-code");
        Assert.Null((await claude.CallAsync("get_status")).News);

        await app.Ok("add_machine", new { address = "10.0.0.7", name = "Shop" });
        var told = await claude.CallAsync("list_machines");
        var again = await claude.CallAsync("list_machines");

        Assert.StartsWith("Since your last call:", told.News);
        Assert.Contains("- the user: Add machine: Shop", told.News);
        Assert.Null(again.News); // said once
    }

    [Fact]
    public async Task ArgumentsThatDoNotFitAreRefusedInWordsAlsoForAClient()
    {
        await using var app = McpTestApp.Start();
        var claude = await app.ConnectAsync("claude-code");

        var unknown = await claude.CallAsync("get_machine", new { machine = "Shop", colour = "red" });
        var absent = await claude.CallAsync("get_machine");
        var empty = await claude.CallAsync("set_activity", new { text = (string?)null, machine = (string?)null });

        Assert.True(unknown.IsError);
        Assert.Contains("get_machine has no parameter colour", unknown.Text);
        Assert.Contains("get_machine needs machine", absent.Text);
        Assert.False(empty.IsError); // an argument given as null counts as left out
    }

    [Fact]
    public async Task OnlyProgramsOnThisComputerAreAnsweredAndNoWebPage()
    {
        await using var app = McpTestApp.Start();
        var http = await app.ListenAsync();

        var script = await app.ScriptCallAsync("get_status");
        var page = await app.ScriptCallAsync("get_status", origin: "https://example.com");
        var own = await app.ScriptCallAsync("get_status", origin: "http://localhost:5185");
        using var request = new HttpRequestMessage(HttpMethod.Post, TinkerCncMcp.Path) { Content = new StringContent("{}") };
        request.Headers.Add("Origin", "https://example.com");
        using var mcp = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, script.Status);
        Assert.Contains("\"app\":\"TinkerCNC\"", script.Text);
        Assert.Equal(HttpStatusCode.Forbidden, page.Status);
        Assert.Equal(HttpStatusCode.OK, own.Status);
        Assert.Equal(HttpStatusCode.Forbidden, mcp.StatusCode);
    }

    // A script acts as the user: no click is asked for. So nothing answers there unless the owner said so.
    [Fact]
    public async Task TheDoorForScriptsIsClosedUnlessItsSettingOpensIt()
    {
        await using var app = McpTestApp.Start(scripts: false);

        var script = await app.ScriptCallAsync("get_status");
        var client = await app.ConnectAsync("claude-code");

        Assert.Equal(HttpStatusCode.NotFound, script.Status);
        Assert.False((await client.CallAsync("get_status")).IsError); // the MCP server is there all the same
    }

    [Fact]
    public async Task AScriptOnThisComputerActsAsTheUserAndIsToldWhyInWords()
    {
        await using var app = McpTestApp.Start();

        var added = await app.ScriptCallAsync("add_machine", new { address = "10.0.0.7", name = "Shop" });
        var refused = await app.ScriptCallAsync("get_machine", new { machine = "nope" });
        var broken = await app.ScriptCallAsync("get_machine", "not json");

        Assert.Equal(HttpStatusCode.OK, added.Status);
        Assert.Equal((HttpStatusCode)422, refused.Status);
        Assert.Contains("There is no machine \"nope\". The machines are: Shop (10.0.0.7)", refused.Text);
        Assert.Equal((HttpStatusCode)422, broken.Status);
        Assert.Contains(app.Get<WorkLog>().Last(5), h => h.ActorId == Actor.User.Id);
    }
}
