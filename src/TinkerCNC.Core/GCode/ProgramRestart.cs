using System.Globalization;
using System.Text;
using TinkerCNC.Localization;

namespace TinkerCNC.GCode;

/// <summary>
/// The modal state of a program at some line: what earlier lines have set and later lines rely on without repeating
/// it. A program that starts at that line needs it restated first.
/// </summary>
/// <param name="UnitScale">1 for millimetres (<c>G21</c>), 25.4 for inches (<c>G20</c>).</param>
/// <param name="Absolute"><c>G90</c> (true) or <c>G91</c>.</param>
/// <param name="Plane"><c>G17</c>, <c>G18</c> or <c>G19</c>.</param>
/// <param name="WorkOffset"><c>G54</c> to <c>G59</c>.</param>
/// <param name="FeedMmPerMin">The feed rate of the cutting moves last set (0 when none yet).</param>
/// <param name="MotionCode">The motion mode in force: 0 to 3 for <c>G0</c> to <c>G3</c>.</param>
/// <param name="Spindle">3 or 4 while the spindle turns (<c>M3</c>/<c>M4</c>), null when it is off.</param>
/// <param name="SpindleSpeed">The <c>S</c> word last set.</param>
/// <param name="Mist"><c>M7</c> on (the machine's air or mist output).</param>
/// <param name="Flood"><c>M8</c> on.</param>
/// <param name="RapidMmPerMin">
/// The rate of the rapid moves last set by an <c>F</c> on a <c>G0</c> line (0 when none yet): the firmware keeps it
/// apart from <paramref name="FeedMmPerMin"/>.
/// </param>
public sealed record ModalState(
    double UnitScale, bool Absolute, int Plane, int WorkOffset, double FeedMmPerMin, int MotionCode, int? Spindle, double SpindleSpeed,
    bool Mist, bool Flood, double RapidMmPerMin = 0)
{
    /// <summary>What the firmware assumes when a program begins.</summary>
    public static readonly ModalState Default = new(1, true, 17, 54, 0, 0, null, 0, false, false);

    /// <summary>The lines that put a program into this state, in the order they are needed.</summary>
    public IEnumerable<string> ToLines()
    {
        yield return UnitScale == 1 ? "G21" : "G20";
        yield return Absolute ? "G90" : "G91";
        yield return $"G{Plane}";
        yield return $"G{WorkOffset}";
        if (Mist) yield return "M7";
        if (Flood) yield return "M8";
        if (Spindle is { } spindle) yield return $"M{spindle} S{N(SpindleSpeed)}";
        foreach (var line in FeedLines()) yield return line;
    }

    /// <summary>
    /// The rates and the motion mode in force, in the program's own unit. On the firmware an <c>F</c> sets the rate of
    /// its line's motion mode only: the rapid rate goes on a <c>G0</c> and the cutting feed on a <c>G1</c>
    /// (<c>G0 F300</c> would slow all rapids to 300 mm/min and leave the cuts at whatever the machine had). A bare
    /// <c>G0</c> or <c>G1</c> follows when these leave the other mode than the program's, which changes nothing but
    /// the motion mode; an arc mode can't be set without an arc, so the copy names it on its first arc
    /// (<see cref="ModalMotion"/>).
    /// </summary>
    public IEnumerable<string> FeedLines()
    {
        if (RapidMmPerMin > 0) yield return $"G0 F{N(RapidMmPerMin / UnitScale)}";
        if (FeedMmPerMin > 0) yield return $"G1 F{N(FeedMmPerMin / UnitScale)}";
        var mode = Math.Min(MotionCode, 1);
        var left = FeedMmPerMin > 0 ? 1 : RapidMmPerMin > 0 ? 0 : mode;
        if (left != mode) yield return $"G{mode}";
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// The motion mode the first cutting move of a copy relies on. A program names its mode once for a run of moves
/// (<c>G3 X… I…</c>, then lines of <c>X… I…</c> only), and the lines put before a copy can leave the machine in
/// <c>G0</c> or <c>G1</c> only (<see cref="ModalState.FeedLines"/>): a copy that begins inside a run of arcs would have
/// them cut as straight lines to their ends. So the first cutting move gets its mode written out when the program was
/// in an arc mode there and no line before the move names another.
/// </summary>
internal static class ModalMotion
{
    private static readonly int[] Arcs = [2, 3];

    private static readonly int[] Modes = [0, 1, 2, 3];

    /// <summary>
    /// The program's lines from <paramref name="fromLine"/> (1-based) to the end, for a copy whose earlier lines have
    /// put the machine into <paramref name="modal"/> as far as they can.
    /// </summary>
    public static IEnumerable<string> WrittenOut(GCodeAnalysis analysis, int fromLine, ModalState modal)
    {
        var rest = analysis.Lines.Skip(fromLine - 1);
        if (!Arcs.Contains(modal.MotionCode)) return rest;
        // The arc mode holds up to the first line that cuts or names a mode: that line relies on it when it names none.
        var first = Enumerable.Range(fromLine, Math.Max(0, analysis.LineCount - fromLine + 1))
            .FirstOrDefault(n => analysis.IsFeedMove(n) || NamesMode(analysis.Lines[n - 1]));
        var relies = first > 0 && !NamesMode(analysis.Lines[first - 1]);
        return relies ? rest.Select((text, index) => index == first - fromLine ? $"G{modal.MotionCode} {text}" : text) : rest;
    }

    /// <summary>A <c>G0</c> to <c>G3</c> on the line, or an <c>F</c> at its beginning, which the firmware takes for a <c>G1</c>.</summary>
    private static bool NamesMode(string text)
    {
        var line = GCodeLine.Parse(text);
        return line.Codes('G').Any(Modes.Contains) || line.Words is [('F', _), ..];
    }
}

/// <summary>A copy of a program that begins later than its first line, ready to upload.</summary>
/// <param name="Description">Where it comes from, for people.</param>
/// <param name="Preamble">The lines put before the program's own (to show what the copy does first).</param>
/// <param name="ToolMeasuredByLine">
/// The copy's line (1-based) by which it has measured its tool again (<see cref="ToolCalibration"/>), the line after
/// the measurement; null when it does not measure it.
/// </param>
public sealed record RestartProgram(
    string FileName, byte[] Content, Text Description, IReadOnlyList<string>? Preamble = null, int? ToolMeasuredByLine = null);

/// <summary>
/// Restarts a program at a tool operation after it ended early: the firmware plays a file from its first line only
/// (and jumps inside a paused program without restating anything), so a trimmed copy is made: a comment, the modal
/// state the program was in at that point (<see cref="ModalState.ToLines"/>), the operation's tool number when its
/// tool change does not name it, then the lines from the operation's tool change to the end. The machine asks for the
/// tool as usual, or carries on if it is in the spindle already.
/// </summary>
public static class ProgramRestart
{
    /// <summary>The copy of <paramref name="fileName"/> that starts at <paramref name="segment"/>.</summary>
    public static RestartProgram From(GCodeAnalysis analysis, string fileName, ToolSegment segment)
    {
        var lines = new List<string>
        {
            $"; TinkerCNC: {fileName} from {segment.Label} (line {segment.StartLine} of {analysis.LineCount})",
        };
        lines.AddRange(segment.ModalAtStart.ToLines());
        // The tool change names its tool on an earlier line ("T4", then "M6"): without it the machine would change to
        // whatever tool it last heard of.
        if (segment.ToolNumber is { } tool && !GCodeLine.Parse(analysis.Lines[segment.StartLine - 1]).Has('T')) lines.Add($"T{tool}");
        lines.AddRange(ModalMotion.WrittenOut(analysis, segment.StartLine, segment.ModalAtStart));
        var text = string.Join('\n', lines) + "\n";
        return new RestartProgram(NameFor(fileName, segment), Encoding.UTF8.GetBytes(text),
            CoreTexts.Of("Restart.Description", fileName, segment.DisplayLabel));
    }

    /// <summary><c>part_from_T6.nc</c>; an operation without a tool number is named by its position.</summary>
    public static string NameFor(string fileName, ToolSegment segment)
    {
        var dot = fileName.LastIndexOf('.');
        var (stem, extension) = dot <= 0 ? (fileName, "") : (fileName[..dot], fileName[dot..]);
        var at = segment.ToolNumber is { } tool ? $"T{tool}" : $"op{segment.Index + 1}";
        return $"{stem}_from_{at}{extension}";
    }
}
