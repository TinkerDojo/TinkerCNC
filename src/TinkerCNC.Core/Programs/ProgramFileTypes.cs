namespace TinkerCNC.Programs;

/// <summary>
/// The file types a G-code program comes in: what the dashboard offers when a file is chosen, and all a tool reads
/// from a path it is given.
/// </summary>
public static class ProgramFileTypes
{
    public static IReadOnlyList<string> Extensions { get; } = [".nc", ".gcode", ".ngc", ".tap", ".txt", ".cnc"];

    /// <summary>The types as a file field takes them.</summary>
    public static string Accept { get; } = string.Join(',', Extensions);

    /// <summary>Whether the file at a path is of one of the types, by its ending.</summary>
    public static bool Has(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
