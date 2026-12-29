using TinkerCNC.Programs;

namespace TinkerCNC.Host;

/// <summary>
/// What every G-code file must keep to, wherever it comes from: the browser, a path a tool is given, or text.
/// </summary>
public static class ProgramFile
{
    /// <summary>The largest program that is taken, in bytes.</summary>
    public const long MaxBytes = 100 * 1024 * 1024;

    /// <exception cref="LocalizedException">It is larger than <see cref="MaxBytes"/>.</exception>
    public static void RequireFits(string name, long bytes)
    {
        if (bytes > MaxBytes) throw new LocalizedException(HostTexts.Of("Program.TooLarge", name, MaxBytes / 1024 / 1024));
    }

    /// <summary>
    /// A program's name without the folders before it, whatever system the path came from. The name becomes part of
    /// commands to the machine (upload, play), where a line break would begin a command of its own, so a name with
    /// control characters is refused.
    /// </summary>
    /// <exception cref="LocalizedException">It is no file name.</exception>
    public static string NameOf(string path)
    {
        var name = StoredFiles.FileNameOf(path);
        return string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Any(char.IsControl)
            ? throw new LocalizedException(HostTexts.Of("Program.BadName"))
            : name;
    }
}
