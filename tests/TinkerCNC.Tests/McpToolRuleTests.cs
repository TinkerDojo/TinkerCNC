using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>
/// The rules every tool keeps, as a client of the MCP server sees them (docs/mcp.md lists them). What single tools do
/// is tested beside the part of the app they work on.
/// </summary>
public sealed partial class McpToolRuleTests
{
    [GeneratedRegex("^[a-z]+(_[a-z0-9]+)*$")]
    private static partial Regex SnakeCase();

    private static readonly string[] ReadingWords = ["get_", "list_", "find_"];
    private static readonly string[] LosingWords = ["delete_", "remove_", "clear_"];

    private static bool Reads(string name) => ReadingWords.Any(word => name.StartsWith(word, StringComparison.Ordinal));

    private static bool Loses(string name) => LosingWords.Any(word => name.StartsWith(word, StringComparison.Ordinal));

    [Fact]
    public void EveryToolHasAPlainNameATitleAndSaysWhatItDoes()
    {
        var tools = ToolRunner.All.ToList();

        Assert.NotEmpty(tools);
        Assert.All(tools, t =>
        {
            Assert.Matches(SnakeCase(), t.Name);
            Assert.Equal(t.Name, t.Tool.Name);
            Assert.False(string.IsNullOrWhiteSpace(t.Tool.Title), $"{t.Name} has no title");
            Assert.True((t.Method.GetCustomAttribute<DescriptionAttribute>()?.Description.Length ?? 0) > 40, $"{t.Name} does not say what it does");
            Assert.True(t.Method.ReturnType == typeof(Task<CallToolResult>), $"{t.Name} must return Task<CallToolResult> (use workspace.Run)");
        });
    }

    [Fact]
    public void EveryParameterIsWrittenInSnakeCaseAndExplained()
    {
        var parameters = ToolRunner.All
            .SelectMany(t => t.Method.GetParameters().Select(p => (t.Name, Parameter: p)))
            .Where(p => p.Parameter.ParameterType != typeof(CancellationToken));

        Assert.All(parameters, p =>
        {
            Assert.Matches(SnakeCase(), p.Parameter.Name!);
            Assert.False(
                string.IsNullOrWhiteSpace(p.Parameter.GetCustomAttribute<DescriptionAttribute>()?.Description),
                $"{p.Name}: {p.Parameter.Name} is not explained");
        });
    }

    [Fact]
    public void AClientIsToldWhichToolsOnlyReadAndWhichLoseSomething()
    {
        var tools = ToolRunner.All.ToDictionary(t => t.Name, t => t.Tool);

        Assert.All(tools.Where(t => Reads(t.Key)), t => Assert.True(t.Value.ReadOnly, $"{t.Key} only reads"));
        Assert.All(tools.Where(t => t.Value.ReadOnly), t => Assert.True(Reads(t.Key), $"{t.Key} is read-only, so it is named get_, list_ or find_"));
        Assert.All(tools.Where(t => Loses(t.Key)), t => Assert.True(t.Value.Destructive, $"{t.Key} loses something"));
        // Everything else says that it does not, so a client need not ask the user before each change.
        Assert.All(tools.Where(t => !t.Value.ReadOnly && !Loses(t.Key)), t => Assert.False(t.Value.Destructive, $"{t.Key} loses nothing"));
        // The app talks to the machines on the local network and to nothing else.
        Assert.All(tools, t => Assert.False(t.Value.OpenWorld, $"{t.Key} reaches nothing beyond the machines"));
    }

    // A machine is real: nobody adds a tool that changes something without deciding whose step it is.
    [Fact]
    public void EveryToolThatChangesSomethingSaysWhoseStepItIs()
    {
        Assert.All(ToolRunner.All, t =>
        {
            var users = t.Method.GetCustomAttribute<UserStepAttribute>() is not null;
            var own = t.Method.GetCustomAttribute<OwnStepAttribute>();
            if (t.Tool.ReadOnly)
            {
                Assert.False(users || own is not null, $"{t.Name} only reads: it is nobody's step");
                return;
            }
            Assert.True(users ^ (own is not null), $"{t.Name} changes something: mark it [UserStep] or [OwnStep(\"why it needs no click\")], one of the two");
            Assert.True(users || own!.Why.Length > 20, $"{t.Name}: say why an AI may do this without the user's click");
        });
    }

    [Fact]
    public void AToolWhoseStepIsTheUsersSaysSoToTheClient()
    {
        var steps = ToolRunner.All.Where(t => ToolRunner.IsUserStep(t.Name)).ToList();

        Assert.NotEmpty(steps);
        Assert.All(steps, t => Assert.EndsWith(UserStepAttribute.Note, t.Method.GetCustomAttribute<DescriptionAttribute>()!.Description));
        Assert.All(steps, t => Assert.Contains(t.Method.GetParameters(), p => p.ParameterType == typeof(CancellationToken)));
    }

    [Fact]
    public async Task AToolThatCannotDoItAnswersWithTheReasonAndWhatToDo()
    {
        await using var app = McpTestApp.Start();

        var missing = await app.Refused("get_machine", new { machine = "nope" });
        var unknown = await app.Refused("get_machine", new { machine = "nope", colour = "red" });
        var absent = await app.Refused("get_machine", new { });
        var wrong = await app.Refused("set_activity", new { setup = "long" });

        Assert.Contains("There is no machine \"nope\"", missing);
        Assert.Contains("colour", unknown);
        Assert.Contains("machine (needed)", absent);
        Assert.Contains("setup cannot be \"long\"; it is a number", wrong);
        Assert.Contains("no tool", await app.Refused("make_coffee"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheDashboardGetsTheReasonAsTheServicesGaveIt()
    {
        await using var app = McpTestApp.Start();

        var answer = await app.Call("get_machine", new { machine = "nope" });

        // The dashboard shows it in its own language: it needs the text, not the English sentence.
        var error = Assert.IsAssignableFrom<TinkerCNC.Localization.ILocalizedException>(answer.Error);
        Assert.Equal("Machine.NoneKnown", error.Text.Key);
    }
}
