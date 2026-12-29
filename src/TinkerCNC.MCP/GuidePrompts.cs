namespace TinkerCNC.MCP;

/// <summary>
/// The guides once more, in the two forms MCP has for them: as prompts, which a user starts from their client's menu,
/// and as resources, which a client can attach to a conversation.
/// </summary>
public static class GuidePrompts
{
    public static IEnumerable<McpServerPrompt> Prompts() => GuideLibrary.All.Select(guide => McpServerPrompt.Create(
        ([Description("What to do, in your own words. Leave out to be asked.")] string? request = null) => Text(guide, request),
        new McpServerPromptCreateOptions { Name = guide.Name, Title = guide.Title, Description = guide.Summary }));

    public static IEnumerable<McpServerResource> Resources() => GuideLibrary.All.Select(guide => McpServerResource.Create(
        () => guide.Text,
        new McpServerResourceCreateOptions
        {
            UriTemplate = Address(guide),
            Name = guide.Name,
            Title = guide.Title,
            Description = guide.Summary,
            MimeType = "text/markdown",
        }));

    public static string Address(Guide guide) => $"tinkercnc://guides/{guide.Name}";

    /// <summary>What a prompt says to the AI: what the user wants, then how it is done here.</summary>
    public static string Text(Guide guide, string? request) =>
        (string.IsNullOrWhiteSpace(request)
            ? "Work with me at my CNC machine in TinkerCNC."
            : $"Work with me at my CNC machine in TinkerCNC: {request.Trim()}") +
        "\nCall get_briefing first" + (string.IsNullOrWhiteSpace(request) ? ", then ask me what I want where it is not clear." : ".") +
        " Follow this guide:\n\n" + guide.Text;
}
