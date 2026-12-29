using System.Reflection;

namespace TinkerCNC.MCP;

/// <summary>One guide: how a part of the work at a machine is done well with TinkerCNC's tools.</summary>
/// <param name="Name">Its short name: "running-a-job".</param>
/// <param name="Summary">One sentence: when to read it.</param>
/// <param name="Text">The guide itself, as Markdown.</param>
public sealed record Guide(string Name, string Title, string Summary, string Text);

/// <summary>
/// The know-how TinkerCNC brings with it, so any AI that connects can work well: the files in <c>Guides/</c>, which
/// are part of this assembly. An AI reads them with the tools list_guides and get_guide; a client can also offer them
/// as prompts and resources (<see cref="GuidePrompts"/>).
///
/// A file starts with its title and summary between two lines of <c>---</c>, as in many Markdown tools.
/// </summary>
public static class GuideLibrary
{
    private const string Prefix = "guide:";

    // The order of the work; a guide that is not named here comes last.
    private static readonly string[] Order =
        ["working-together", "safety", "running-a-job", "setups-and-queue", "watching-a-job", "trouble"];

    public static IReadOnlyList<Guide> All { get; } = Read();

    public static Guide Get(string name) =>
        All.FirstOrDefault(g => string.Equals(g.Name, name.Trim().Replace('_', '-'), StringComparison.OrdinalIgnoreCase))
        ?? throw new NotAllowedException($"There is no guide named {name}. The guides are: {string.Join(", ", All.Select(g => g.Name))}.");

    private static List<Guide> Read()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
                return Parse(n[Prefix.Length..], reader.ReadToEnd());
            })
            .OrderBy(g => Array.IndexOf(Order, g.Name) is >= 0 and var place ? place : Order.Length)
            .ThenBy(g => g.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static Guide Parse(string name, string file)
    {
        var parts = file.ReplaceLineEndings("\n").Split("---\n", 3);
        if (parts.Length < 3 || parts[0].Length > 0) throw new InvalidOperationException($"The guide {name} does not start with its title and summary.");
        var head = parts[1].Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .ToDictionary(pair => pair[0].Trim(), pair => pair[1].Trim());
        return new Guide(name, head["title"], head["summary"], parts[2].Trim() + "\n");
    }
}
