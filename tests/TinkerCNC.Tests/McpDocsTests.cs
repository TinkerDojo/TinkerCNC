using System.Reflection;
using System.Runtime.CompilerServices;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>
/// The page that tells a user what an AI may do (docs/mcp.md) lists every tool with whose step it is. A tool that
/// was added, renamed or moved from "on its own" to "your click" without the page saying so fails here.
/// </summary>
public sealed class McpDocsTests
{
    private static readonly string Page = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "mcp.md"));

    private static string StepOf(MethodInfo tool, bool readOnly) =>
        readOnly ? "reads" : tool.GetCustomAttribute<UserStepAttribute>() is not null ? "your click" : "on its own";

    [Fact]
    public void ThePageListsEveryToolWithWhoseStepItIs()
    {
        var missing = ToolRunner.All
            .Select(t => $"| `{t.Name}` | {t.Tool.Title} | {StepOf(t.Method, t.Tool.ReadOnly)} |")
            .Where(row => !Page.Contains(row, StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0, "docs/mcp.md lacks these rows (it lists every tool):\n" + string.Join('\n', missing));
    }

    [Fact]
    public void ThePageListsNoToolThatIsGone()
    {
        var listed = Page.Split('\n').Where(line => line.StartsWith("| `", StringComparison.Ordinal)).Select(line => line.Split('`')[1]);

        Assert.All(listed, name => Assert.Contains(name, ToolRunner.Names));
    }

    [Fact]
    public void TheStepsThatWaitForTheUsersClickAreNamedInWords()
    {
        var steps = ToolRunner.All.Where(t => ToolRunner.IsUserStep(t.Name)).ToList();

        Assert.All(steps, t => Assert.Contains($"| {t.Tool.Title} | `{t.Name}` |", Page));
    }

    private static string RepositoryRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}

/// <summary>The guides an AI reads before it works: they must not send it to a tool that is not there.</summary>
public sealed partial class McpGuideTests
{
    [System.Text.RegularExpressions.GeneratedRegex("`([a-z]+(?:_[a-z0-9]+)+)`")]
    private static partial System.Text.RegularExpressions.Regex Named();

    // Written like a tool's name, and not one: the values and parameters the guides explain.
    private static readonly string[] Words =
        ["work_origin", "bed_corner", "head_position", "xyz_probe", "z_probe", "scan_margin"];

    [Fact]
    public void EveryGuideHasATitleAndSaysWhenToReadIt()
    {
        Assert.Equal(
            ["working-together", "safety", "running-a-job", "setups-and-queue", "watching-a-job", "trouble"],
            GuideLibrary.All.Select(g => g.Name));
        Assert.All(GuideLibrary.All, g =>
        {
            Assert.False(string.IsNullOrWhiteSpace(g.Title));
            Assert.True(g.Summary.Length > 40, $"{g.Name}: the summary says when to read it");
            Assert.StartsWith("# ", g.Text);
        });
    }

    [Fact]
    public void AGuideNamesOnlyToolsThatExist()
    {
        var unknown = GuideLibrary.All
            .SelectMany(g => Named().Matches(g.Text).Select(m => (Guide: g.Name, Tool: m.Groups[1].Value)))
            .Where(named => !ToolRunner.Names.Contains(named.Tool) && !Words.Contains(named.Tool))
            .Select(named => $"{named.Guide}: {named.Tool}")
            .Distinct()
            .ToList();

        Assert.True(unknown.Count == 0, "The guides name tools that do not exist:\n" + string.Join('\n', unknown));
    }

    [Fact]
    public async Task AnAiReadsTheGuidesThroughToolsAndIsToldWhichThereAre()
    {
        await using var app = McpTestApp.Start();

        var list = await app.AiOk("list_guides");
        var guide = await app.AiOk("get_guide", new { name = "safety" });
        var missing = await app.AiRefused("get_guide", new { name = "cooking" });

        Assert.Equal(6, list.Items("guides").Count);
        Assert.Equal("working-together", list.Text("guides.0.name"));
        Assert.Contains("Stopping is always yours", guide.Text("text"));
        Assert.Contains("The guides are: working-together, safety", missing);
    }
}
