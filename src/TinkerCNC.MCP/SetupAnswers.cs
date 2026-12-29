using TinkerCNC.GCode;
using TinkerCNC.Programs;

namespace TinkerCNC.MCP;

/// <summary>A setup, its files and a file's program, in the form the setup tools answer them.</summary>
public static class SetupAnswers
{
    /// <summary>The most lines of a program one answer holds.</summary>
    public const int MaxLines = 500;

    /// <summary>Where a line is cut: G-code is shorter, but any file can be in a setup.</summary>
    private const int MaxLineLength = 200;

    /// <summary>A setup in the list: which it is, its files, and when it last ran.</summary>
    public static object Listed(SetupEntry entry, IReadOnlyList<string> loadedOn) => new
    {
        setup = entry.Setup.Id,
        name = entry.Setup.Name,
        files = entry.Files.Select(f => new { file = f.File.Id, name = f.File.OriginalFileName, deleted = f.File.DeletedUtc, missing = Only(f.FileMissing) }).ToList(),
        last_started = entry.Setup.LastStartedUtc,
        loaded_on = loadedOn.Count > 0 ? loadedOn : null,
        deleted = entry.Setup.DeletedUtc,
    };

    /// <summary>A setup as its page shows it.</summary>
    public static object Whole(SetupEntry entry, IReadOnlyList<string> loadedOn) => new
    {
        setup = entry.Setup.Id,
        name = entry.Setup.Name,
        notes = entry.Setup.Notes,
        files = entry.Files.Select(File).ToList(),
        options = entry.Setup.Options,
        created = entry.Setup.CreatedUtc,
        changed = entry.Setup.UpdatedUtc,
        run_count = entry.Setup.RunCount,
        last_started = entry.Setup.LastStartedUtc,
        loaded_on = loadedOn.Count > 0 ? loadedOn : null,
        deleted = entry.Setup.DeletedUtc,
    };

    /// <summary>One file of a setup, as its row on the setup's page shows it.</summary>
    public static object File(SetupFileEntry entry) => new
    {
        file = entry.File.Id,
        name = entry.File.OriginalFileName,
        size_bytes = entry.Size,
        missing = Only(entry.FileMissing),
        added = entry.File.CreatedUtc,
        changed = entry.File.UpdatedUtc,
        run_count = entry.File.RunCount,
        last_started = entry.File.LastStartedUtc,
        deleted = entry.File.DeletedUtc,
    };

    /// <summary>What a program is: how long, how large, with which tools, in which order.</summary>
    public static object Program(GCodeAnalysis program) => new
    {
        line_count = program.LineCount,
        estimated_seconds = Math.Round(program.Times.Total, 1),
        cutting_area = Area(program.Toolpath.CutBounds()),
        work_offset = $"G{program.CuttingWorkOffset}",
        tools = program.Segments.Where(s => s.ToolNumber is not null).DistinctBy(s => s.ToolNumber)
            .Select(s => new { number = s.ToolNumber, name = s.Tool?.Name, type = s.Tool?.Type, diameter = s.Tool?.Diameter }).ToList(),
        operations = program.Segments.Select(s => new
        {
            number = s.Index + 1,
            name = s.Label,
            first_line = s.StartLine,
            last_line = s.EndLine,
            estimated_seconds = Math.Round(s.Seconds, 1),
        }).ToList(),
    };

    /// <summary>Some lines of a program, at most <see cref="MaxLines"/>.</summary>
    /// <param name="from">The first, counted from 1; null for the program's first.</param>
    /// <param name="to">The last; null for as many as one answer holds.</param>
    public static object Lines(GCodeAnalysis program, int? from, int? to)
    {
        var first = from ?? 1;
        var asked = Math.Min(to ?? program.LineCount, program.LineCount);
        if (first < 1 || first > asked) throw new LocalizedException(McpTexts.Of("Setup.NoSuchLines", program.LineCount));
        var last = (int)Math.Min(asked, (long)first + MaxLines - 1);
        return new
        {
            first_line = first,
            last_line = last,
            cut_short = Only(last < asked),
            text = program.Lines.Skip(first - 1).Take(last - first + 1).Select(Cut).ToList(),
        };
    }

    private static object? Area(ToolpathBounds? area) => area is null ? null : new
    {
        x = new { min = Mm(area.MinX), max = Mm(area.MaxX) },
        y = new { min = Mm(area.MinY), max = Mm(area.MaxY) },
        z = new { min = Mm(area.MinZ), max = Mm(area.MaxZ) },
    };

    private static double Mm(double value) => Math.Round(value, 3);

    private static string Cut(string line) => line.Length > MaxLineLength ? line[..MaxLineLength] + "…" : line;

    // What is worth a word only when it is so.
    private static bool? Only(bool so) => so ? true : null;
}
