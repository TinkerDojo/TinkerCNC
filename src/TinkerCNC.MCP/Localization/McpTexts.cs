namespace TinkerCNC.MCP.Localization;

/// <summary>
/// The texts of the tools that a person reads (<c>Localization/en.json</c>, <c>de.json</c>, …): the step an AI asks
/// the user to allow, what somebody is doing, and why a tool could not do what the dashboard asked. What only an AI
/// reads (a tool's description, the guides, a refusal that only an AI can meet) is English and stands in the code.
/// </summary>
public static class McpTexts
{
    public static TextCatalog Catalog { get; } = TextCatalog.Embedded(typeof(McpTexts).Assembly);

    public static Text Of(string key, params object?[] args) => Catalog.Of(key, args);

    public static Text Count(string key, long count, params object?[] args) => Catalog.Count(key, count, args);
}
