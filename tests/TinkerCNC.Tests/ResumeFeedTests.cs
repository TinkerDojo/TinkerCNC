using System.Text;
using TinkerCNC.GCode;
using TinkerCNC.Jobs;

namespace TinkerCNC.Tests;

/// <summary>
/// The speeds a machine moves at while it runs a program, as its firmware keeps them (Robot, GcodeDispatch): one rate
/// for rapid moves and one for cutting moves. An <c>F</c> word sets the rate of its line's motion mode, and a line
/// that begins with <c>F</c> counts as <c>G1</c>. A line without a <c>G0</c> to <c>G3</c> moves by the mode of the
/// last line that had one. Written apart from the estimator, to check the copies of a program against the program
/// itself.
/// </summary>
internal static class MachineRates
{
    private static readonly int[] NotAMove = [4, 10, 28, 38, 92];

    /// <summary>The rate (mm/min) every line moves at: null for a line that does not move, 0 for a rate never set.</summary>
    public static List<double?> Of(IEnumerable<string> lines) => Moves(lines).Select(m => m?.Rate).ToList();

    /// <summary>The motion mode (0 to 3 for <c>G0</c> to <c>G3</c>) every line moves by: null for a line that does not move.</summary>
    public static List<int?> Modes(IEnumerable<string> lines) => Moves(lines).Select(m => m?.Mode).ToList();

    private static List<(int Mode, double Rate)?> Moves(IEnumerable<string> lines)
    {
        var (rapid, feed, scale, mode) = (0.0, 0.0, 1.0, 0);
        var rates = new List<(int, double)?>();
        foreach (var line in lines.Select(GCodeLine.Parse))
        {
            var codes = line.Codes('G').ToList();
            if (codes.Contains(20)) scale = 25.4;
            if (codes.Contains(21)) scale = 1;
            if (line.Words is [('F', _), ..]) mode = 1;
            mode = codes.Where(c => c is >= 0 and <= 3).Select(c => (int?)c).LastOrDefault() ?? mode;
            if (line['F'] is { } word) (rapid, feed) = mode == 0 ? (word * scale, feed) : (rapid, word * scale);
            var moves = "XYZA".Any(line.Has) && !codes.Intersect(NotAMove).Any() && !line.Codes('M').Any();
            rates.Add(moves ? (mode, mode == 0 ? rapid : feed) : null);
        }
        return rates;
    }

    /// <summary>The rates of the moves in their order, each once while it lasts.</summary>
    public static List<double> Changes(IEnumerable<double?> rates)
    {
        var changes = new List<double>();
        foreach (var rate in rates.OfType<double>().Where(rate => changes.Count == 0 || changes[^1] != rate)) changes.Add(rate);
        return changes;
    }
}

public class ResumeFeedTests
{
    /// <summary>Two cuts 0.2 mm deep: down at 60 mm/min, along at 240 mm/min, the rapid rate named on every retract.</summary>
    private const string Pocket = """
        G90 G21 G17 G54
        M6 T1
        M3 S12000
        G0 Z5 F3000
        G0 X10 Y10
        G1 Z-0.2 F60
        G1 X20 F240
        G1 Y20
        G1 X10
        G1 Y10
        G0 Z5 F3000
        G0 X30 Y10
        G1 Z-0.2 F60
        G1 X40 F240
        G1 Y20
        G2 X30 Y10 I-5 J-5
        G0 Z5 F3000
        M5
        M30
        """;

    /// <summary>Rows that go on at the cutting feed after a hop: the retract names the rapid rate, the next cut no feed.</summary>
    private const string Rows = """
        G90 G21
        M3 S12000
        G0 Z5 F3000
        G0 X0 Y0
        G1 Z-0.2 F60
        G1 X10 F240
        G0 Z1 F3000
        G0 X0 Y1
        G1 X1 Z-0.2
        G1 X10
        F120
        X0
        G0 Z5
        M30
        """;

    /// <summary>Circles cut as runs of arcs that name <c>G3</c> or <c>G2</c> once, as CAM programs write them.</summary>
    private const string Rings = """
        G90 G21
        M3 S12000
        G0 Z5 F3000
        G0 X10 Y0
        G1 Z-0.2 F60
        G3 X0 Y10 I-10 J0 F240
        X-10 Y0 I0 J-10
        X0 Y-10 I10 J0
        M8
        X10 Y0 I0 J10
        G1 X12
        G2 X0 Y-12 I-12 J0
        X-12 Y0 I0 J12
        G0 Z5
        M30
        """;

    private static readonly MeasuredHeightMap Tilted = new(new HeightMapArea(-10, -10, 100, 100, 3, 3), [0, 0.1, 0.2, 0, 0.1, 0.2, 0, 0.1, 0.2]);

    private static string[] Lines(RestartProgram copy) => Encoding.UTF8.GetString(copy.Content).TrimEnd('\n').Split('\n');

    private static RestartProgram Resume(string program, int line, MeasuredHeightMap? map = null) =>
        ProgramResume.From(GCodeEstimator.Analyze(program), "part.nc", line, new ResumeContext(-3, map is null ? null : [0, 0, -40], HeightMap: map));

    [Theory]
    [InlineData(Pocket)]
    [InlineData(Rows)]
    [InlineData(Rings)]
    public void Every_line_of_a_resumed_program_runs_at_the_rate_it_had_in_the_whole_one(string program)
    {
        var analysis = GCodeEstimator.Analyze(program);
        var whole = MachineRates.Of(analysis.Lines);
        Assert.All(Enumerable.Range(1, analysis.LineCount).Where(analysis.IsFeedMove), line =>
            Assert.Equal(whole.Skip(line - 1), MachineRates.Of(Lines(Resume(program, line))).TakeLast(analysis.LineCount - line + 1)));
    }

    [Theory]
    [InlineData(Pocket)]
    [InlineData(Rows)]
    [InlineData(Rings)]
    public void Every_line_of_a_resumed_program_moves_as_it_did_in_the_whole_one(string program)
    {
        // An arc stays an arc: a copy that begins inside a run of arcs must not have them cut as straight lines.
        var analysis = GCodeEstimator.Analyze(program);
        var whole = MachineRates.Modes(analysis.Lines);
        Assert.All(Enumerable.Range(1, analysis.LineCount), line =>
            Assert.Equal(whole.Skip(line - 1), MachineRates.Modes(Lines(Resume(program, line))).TakeLast(analysis.LineCount - line + 1)));
    }

    [Fact]
    public void A_resume_inside_a_run_of_arcs_names_the_arc()
    {
        // Line 7 is the second arc of the run that line 6 began with G3; line 9 (M8) stands before the fourth.
        Assert.Equal(["G1 F240", "G3 X-10 Y0 I0 J-10", "X0 Y-10 I10 J0"], Lines(Resume(Rings, 7)).SkipWhile(l => l != "G1 F240").Take(3));
        Assert.Equal(["G1 F240", "M8", "G3 X10 Y0 I0 J10", "G1 X12"], Lines(Resume(Rings, 9)).SkipWhile(l => l != "G1 F240").Take(4));
        Assert.Equal(["G1 F240", "G2 X-12 Y0 I0 J12"], Lines(Resume(Rings, 13)).SkipWhile(l => l != "G1 F240").Take(2));
        // A line that names its own mode is left as it is.
        Assert.Equal(["G1 F60", "G3 X0 Y10 I-10 J0 F240"], Lines(Resume(Rings, 6)).SkipWhile(l => l != "G1 F60").Take(2));
    }

    [Theory]
    [InlineData(Pocket)]
    [InlineData(Rows)]
    public void A_resume_on_a_height_map_keeps_the_rates_too(string program)
    {
        var analysis = GCodeEstimator.Analyze(program);
        Assert.All(Enumerable.Range(1, analysis.LineCount).Where(analysis.IsFeedMove), line =>
        {
            // The map splits the moves into pieces, so the lines no longer pair up: the rates must follow each other alike.
            var copy = Resume(program, line, Tilted);
            var rest = MachineRates.Of(Lines(copy)).Skip(copy.Preamble!.Count).ToList();
            Assert.Equal(MachineRates.Changes(MachineRates.Of(analysis.Lines).Skip(line - 1)), MachineRates.Changes(rest));
        });
    }

    [Fact]
    public void A_rapid_rate_is_not_taken_for_the_cutting_feed()
    {
        // Line 9 cuts at the 240 mm/min of line 6; the F3000 between them is the retract's.
        var modal = GCodeEstimator.Analyze(Rows).StateBefore(9).Modal;

        Assert.Equal((240, 3000), (modal.FeedMmPerMin, modal.RapidMmPerMin));
        Assert.Equal(["G0 F3000", "G1 F240", "G0"], modal.FeedLines());
    }

    [Fact]
    public void A_line_that_begins_with_a_feed_sets_the_cutting_feed_and_cuts_on()
    {
        // Line 12 (X0) follows the bare F120 of line 11.
        var modal = GCodeEstimator.Analyze(Rows).StateBefore(12).Modal;

        Assert.Equal((120, 3000, 1), (modal.FeedMmPerMin, modal.RapidMmPerMin, modal.MotionCode));
    }

    [Fact]
    public void Goes_back_into_the_cut_no_faster_than_the_program_went_down()
    {
        // Line 9 is cut at 240 mm/min, 0.2 mm deep; the program went down there from Z5 at 60 mm/min.
        var preamble = Resume(Pocket, 9).Preamble!;

        Assert.Equal(["G1 Z5 F240", "G1 Z-0.2 F60", "G21", "G90", "G0 F3000", "G1 F240"], preamble.SkipWhile(l => !l.StartsWith("G1 Z", StringComparison.Ordinal)));
    }

    [Fact]
    public void Above_the_work_it_comes_down_at_the_feed_in_force()
    {
        // Line 13 is the second way down: before it the tool is at Z5, where every way down began.
        Assert.Contains("G1 Z5 F240", Resume(Pocket, 13).Preamble!);
        Assert.DoesNotContain(Resume(Pocket, 13).Preamble!, l => l.EndsWith("F60", StringComparison.Ordinal));
    }

    [Fact]
    public void The_slow_way_down_ends_at_the_height_the_map_gives()
    {
        // At X20 Y20 the tilted map lies 0.06 mm higher (work zero 0, 0; 0.2 mm over 100 mm, from X-10).
        var preamble = Resume(Pocket, 9, Tilted).Preamble!;

        Assert.Contains("G1 Z5.06 F240", preamble);
        Assert.Contains("G1 Z-0.14 F60", preamble);
    }

    [Fact]
    public void Another_tool_does_not_go_down_at_the_feed_of_the_one_before()
    {
        var analysis = GCodeEstimator.Analyze("G90 G21\nM6 T1\nG0 X0 Y0 Z5\nG1 Z-1 F20\nG1 X5 F100\nG0 Z5\nM6 T2\nG0 X0 Y0 Z5\nG1 X5 Z-1 F400\nG1 X9");

        Assert.Equal(new Descents(5, 20), analysis.StateBefore(6).Descents);
        Assert.Null(analysis.StateBefore(9).Descents);
        Assert.Equal(new Descents(5, 400), analysis.StateBefore(10).Descents);
    }
}
