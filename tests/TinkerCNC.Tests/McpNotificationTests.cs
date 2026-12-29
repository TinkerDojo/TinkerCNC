using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TinkerCNC.Host;
using TinkerCNC.Host.Notifications;
using TinkerCNC.Localization;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>The tools of what the machines report. Answering lets a machine go on, so the user is asked first.</summary>
public sealed class McpNotificationTests
{
    /// <summary>A machine that takes the connection and only keeps what it is sent.</summary>
    private sealed class SilentMachine : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ConcurrentQueue<byte> _received = new();

        public SilentMachine()
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var buffer = new byte[4096];
                int read;
                while ((read = await client.GetStream().ReadAsync(buffer)) > 0)
                    foreach (var one in buffer.AsSpan(0, read)) _received.Enqueue(one);
            });
        }

        public string Address => $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        public int TimesReceived(string command) => Encoding.Latin1.GetString(_received.ToArray()).Split(command).Length - 1;

        public void Dispose() => _listener.Dispose();
    }

    private const string Confirm = "M490.2"; // what lets the machine go on after a tool change

    private static async Task<(MachineSession Session, ToolChangeNotification Note)> WaitingForAToolAsync(McpTestApp app, string address, bool connect = true)
    {
        await app.Ok("add_machine", new { address, name = "Shop mill" });
        if (connect) await app.Ok("connect_machine", new { machine = address });
        else await app.Ok("get_machine", new { machine = address });
        var session = app.Get<MachineSessionManager>().Find(address)!;
        var note = new ToolChangeNotification(2, _ => null);
        app.Get<NotificationCenter>().Get(session).Raise(note);
        return (session, note);
    }

    [Fact]
    public async Task NothingIsListedWhereNothingWasReported()
    {
        await using var app = McpTestApp.Start();

        Assert.Empty((await app.AiOk("list_notifications")).Items("notifications"));
        Assert.Contains("There is no machine", await app.AiRefused("list_notifications", new { machine = "nope" }));
    }

    [Fact]
    public async Task TheListNumbersTheActionsAnOpenOneTakes()
    {
        await using var app = McpTestApp.Start();
        var (session, note) = await WaitingForAToolAsync(app, "10.0.0.7:2222", connect: false);
        app.Get<NotificationCenter>().Get(session).Raise(new MessageNotification(Text.Plain("Queue finished"), Text.Plain("Every job ran."), "info", "check"));

        var all = await app.AiOk("list_notifications"); // of all machines, also one that is not connected

        Assert.Equal(["Queue finished", "Insert T2"], all.Items("notifications").Select(n => n.Text("title")));
        Assert.Empty(all.Items("notifications.0.actions"));
        Assert.Equal(note.Id.ToString("N"), all.Text("notifications.1.id"));
        Assert.Equal("10.0.0.7:2222", all.Text("notifications.1.machine"));
        Assert.Equal((1, "Confirm"), ((int)all.Number("notifications.1.actions.0.action")!, all.Text("notifications.1.actions.0.label")));
    }

    [Fact]
    public async Task WhatStillWaitsIsDismissedWithTheUsersClickAndOnlyWhatIsSettledIsCleared()
    {
        await using var app = McpTestApp.Start();
        var (session, note) = await WaitingForAToolAsync(app, "10.0.0.7:2222", connect: false);
        var still = new ToolChangeNotification(3, _ => null);
        app.Get<NotificationCenter>().Get(session).Raise(still);

        // The machine still waits for its tool: once dismissed, the user could no longer answer it from the list.
        Assert.Contains("needs the user's click", await app.AiRefused("dismiss_notification", new { machine = "Shop mill", notification = note.Id }));
        Assert.True(((IMachineNotification)note).IsOpen);
        app.OpenDashboard(answer: true);
        var dismissed = await app.AiOk("dismiss_notification", new { machine = "Shop mill", notification = note.Id });
        var open = await app.AiOk("list_notifications", new { open_only = true });
        var cleared = await app.AiOk("clear_notifications", new { machine = "Shop mill" });

        Assert.Equal((true, "Dismissed"), (dismissed.Flag("dismissed"), dismissed.Text("resolution")));
        Assert.Equal(still.Id.ToString("N"), Assert.Single(open.Items("notifications")).Text("id"));
        Assert.Equal((1, 1), ((int)cleared.Number("removed")!, (int)cleared.Number("open")!));
        Assert.Same(still, Assert.Single(app.Get<NotificationCenter>().Get(session).Items));
        Assert.Contains("There is no notification", await app.AiRefused("dismiss_notification", new { machine = "Shop mill", notification = note.Id }));
    }

    [Fact]
    public async Task AnAnswerThatCannotBeGivenIsRefusedBeforeTheUserIsAsked()
    {
        await using var app = McpTestApp.Start();
        using var machine = new SilentMachine();
        var (session, note) = await WaitingForAToolAsync(app, machine.Address);
        var toRead = new MessageNotification(Text.Plain("Queue finished"), Text.Plain("Every job ran."), "info", "check");
        var read = new MessageNotification(Text.Plain("Queue stopped"), Text.Plain("A job failed."), "warning", "stop");
        app.Get<NotificationCenter>().Get(session).Raise(read);
        Assert.True((await app.AiOk("dismiss_notification", new { machine = session.Address, notification = read.Id })).Flag("dismissed")); // only to be read: no click
        app.Get<NotificationCenter>().Get(session).Raise(toRead);
        Task<string> Answer(object notification, int action) => app.AiRefused("answer_notification", new { machine = machine.Address, notification, action });

        Assert.Contains("There is no notification \"7\"", await Answer("7", 1));
        Assert.Contains("has no action 0", await Answer(note.Id, 0));
        Assert.Contains("counted from 1 to 1", await Answer(note.Id, 2));
        Assert.Contains("only to be read", await Answer(toRead.Id, 1));
        note.Resolve(Text.Plain("Done on the machine"));
        Assert.Contains("no longer waits for an answer: Done on the machine", await Answer(note.Id, 1));
        await app.Ok("disconnect_machine", new { machine = machine.Address });
        Assert.Contains("is not connected", await Answer(note.Id, 1));
        Assert.Equal(0, machine.TimesReceived(Confirm));
    }

    [Fact]
    public async Task WithoutADashboardAnAiCannotLetTheMachineGoOn()
    {
        await using var app = McpTestApp.Start();
        using var machine = new SilentMachine();
        var (_, note) = await WaitingForAToolAsync(app, machine.Address);

        var refused = await app.AiRefused("answer_notification", new { machine = machine.Address, notification = note.Id, action = 1 });

        Assert.Contains("no TinkerCNC dashboard is open", refused);
        Assert.Contains("Insert T2", refused);
        Assert.Null(note.Resolution);
        Assert.Equal(0, machine.TimesReceived(Confirm));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheUsersClickDecidesWhetherTheMachineGetsTheAnswer(bool allow)
    {
        await using var app = McpTestApp.Start();
        using var machine = new SilentMachine();
        var (_, note) = await WaitingForAToolAsync(app, machine.Address);
        app.OpenDashboard(allow);

        var answer = await app.Call("answer_notification", new { machine = machine.Address, notification = note.Id, action = 1 }, McpTestApp.Ai);

        Assert.Equal(!allow, answer.Result.IsError == true);
        Assert.Equal(allow ? "Confirmed" : null, note.Resolution?.ToString());
        if (allow) await PresenceTests.WaitFor(() => machine.TimesReceived(Confirm) == 1);
        else Assert.Equal(0, machine.TimesReceived(Confirm));
    }

    // Two minutes can pass until the click: what was settled meanwhile is not sent any more.
    [Fact]
    public async Task ANotificationThatWasSettledWhileTheUserWasAskedIsNotAnswered()
    {
        await using var app = McpTestApp.Start();
        using var machine = new SilentMachine();
        var (_, note) = await WaitingForAToolAsync(app, machine.Address);
        app.OpenDashboard();
        var approvals = app.Get<TinkerCNC.Host.Together.Approvals>();

        var asking = app.AiRefused("answer_notification", new { machine = machine.Address, notification = note.Id, action = 1 });
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        var question = approvals.Open.Single();
        note.Resolve(Text.Plain("Done on the machine"));
        approvals.Answer(question.Id, true);

        Assert.Equal("Answer notification: Insert T2 (Confirm)", question.What.ToString());
        Assert.Contains("waiting for T2", question.Wording![0].ToString());
        Assert.Contains("no longer waits", await asking);
        Assert.Equal(0, machine.TimesReceived(Confirm));
    }

    [Fact]
    public async Task TheUsersOwnAnswerPassesAtOnceAndIsGivenOnce()
    {
        await using var app = McpTestApp.Start();
        using var machine = new SilentMachine();
        var (_, note) = await WaitingForAToolAsync(app, machine.Address);
        var answer = new { machine = machine.Address, notification = note.Id, action = 1 };

        var both = await Task.WhenAll(app.Call("answer_notification", answer), app.Call("answer_notification", answer));

        Assert.Single(both, a => a.Result.IsError != true); // a second window that clicks at the same moment
        await PresenceTests.WaitFor(() => machine.TimesReceived(Confirm) == 1);
    }
}
