using TinkerCNC.Programs;

namespace TinkerCNC.MCP;

/// <summary>A file a tool was given, read into memory exactly as it is.</summary>
/// <param name="Name">What the file is called: the name given, or the one it has at its path; without folders.</param>
public sealed record GivenFile(string Name, byte[] Content);

/// <summary>
/// Reads the files tools are given by their path on the computer the app runs on. The limits are those of a file that
/// is chosen in the dashboard, and what does not fit is refused in words. Only program files are read: a tool that
/// took any path would let whoever calls it read every file the app's account can open, by adding it to a setup and
/// asking for its lines.
/// </summary>
public sealed class GivenFiles(AppPaths paths)
{
    /// <param name="name">What to call it; null or blank for the name it has at its path.</param>
    public GivenFile Read(string path, string? name)
    {
        var called = ProgramFile.NameOf(string.IsNullOrWhiteSpace(name) ? path : name);
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) throw new LocalizedException(McpTexts.Of("File.NotFound", path));
        // By what the file is called where it lies, never by the name the caller gives it.
        if (!IsUpload(path) && !ProgramFileTypes.Has(path))
            throw new LocalizedException(McpTexts.Of("File.NotAProgram", Path.GetFileName(path), string.Join(", ", ProgramFileTypes.Extensions)));
        try
        {
            return new GivenFile(called, ReadUpToLimit(path, called));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LocalizedException(McpTexts.Of("File.Unreadable", called, ex.Message));
        }
    }

    // What the dashboard wrote for its own call: the browser's file field chose it, and it has no name of its own there.
    private bool IsUpload(string path) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(paths.Uploads) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    // Counted while reading: not everything that can be opened says how long it is.
    private static byte[] ReadUpToLimit(string path, string called)
    {
        using var file = File.OpenRead(path);
        using var content = new MemoryStream();
        var part = new byte[81920];
        int read;
        while ((read = file.Read(part)) > 0)
        {
            ProgramFile.RequireFits(called, content.Length + read);
            content.Write(part, 0, read);
        }
        return content.ToArray();
    }
}
