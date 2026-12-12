using System.Text;
using TinkerCNC.GCode;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.Storage;

namespace TinkerCNC.Tests;

public class HeightMapReportTests
{
    /// <summary>A real machine's reply to <c>M375.1</c> after leveling 5 × 5 points over 80.128 × 179.303 mm, one message per line.</summary>
    private static readonly string[] Reply =
    [
        "  179.3030|   -0.2820    -0.2250    -0.1273    -0.0137     0.1090 ",
        "  134.4772|   -0.2426    -0.2184    -0.1945    -0.1461    -0.0879 ",
        "   89.6515|   -0.2219    -0.2195    -0.2199    -0.2242    -0.2332 ",
        "   44.8257|   -0.1484    -0.1797    -0.2078    -0.2547    -0.3242 ",
        "    0.0000|    0.0004    -0.0465    -0.0973    -0.1801    -0.2832 ",
        "           -----+----------+----------+----------+----------+-----",
        "           0.0000 20.0320 40.0640 60.0960 80.1280 ",
        "ok",
    ];

    private static readonly HeightMapArea Area = new(-150, -170, 80.128, 179.303, 5, 5);

    [Fact]
    public void Reads_the_labelled_layout_rows_from_the_corner()
    {
        var map = HeightMapReport.Read(Reply, Area)!;

        Assert.Equal(Area, map.Area);
        Assert.Equal(0.0004, map.HeightAt(0, 0));
        Assert.Equal(-0.2832, map.HeightAt(4, 0));   // the corner's row is printed last
        Assert.Equal(-0.2820, map.HeightAt(0, 4));
        Assert.Equal(0.1090, map.HeightAt(4, 4));
        Assert.Equal(-0.1797, map.HeightAt(1, 1));
        Assert.Equal(0.3242, map.LargestDeviation);
    }

    [Fact]
    public void Reads_a_reply_that_came_in_one_piece() =>
        Assert.NotNull(HeightMapReport.Read([string.Join('\n', Reply)], Area));

    [Fact]
    public void Reads_the_plain_layout_rows_from_the_corner()
    {
        var map = HeightMapReport.Read(["0.0000 0.1000", "0.2000 0.3000", "ok"], new HeightMapArea(0, 0, 10, 10, 2, 2))!;

        Assert.Equal([0.0, 0.1, 0.2, 0.3], map.Heights);
    }

    [Fact]
    public void Refuses_a_map_of_another_grid()
    {
        Assert.Null(HeightMapReport.Read(Reply, Area with { Width = 60 }));       // probed over another area
        Assert.Null(HeightMapReport.Read(Reply, Area with { Columns = 4 }));
        Assert.Null(HeightMapReport.Read(Reply, Area with { Rows = 6 }));
        Assert.Null(HeightMapReport.Read(["ok"], Area));                             // no map on
    }

    [Fact]
    public void Refuses_a_map_with_a_point_not_measured() =>
        Assert.Null(HeightMapReport.Read(["nan 0.1", "0.2 0.3", "ok"], new HeightMapArea(0, 0, 10, 10, 2, 2)));
}

public class MeasuredHeightMapTests
{
    // 3 × 2 points over 20 × 10 mm from (100, 50): heights 0, 0.1, 0.4 in the first row and 0.2, 0.3, 0.6 in the second.
    private static readonly MeasuredHeightMap Map = new(new HeightMapArea(100, 50, 20, 10, 3, 2), [0, 0.1, 0.4, 0.2, 0.3, 0.6]);

    [Theory]
    [InlineData(100, 50, 0)]
    [InlineData(110, 50, 0.1)]
    [InlineData(120, 60, 0.5995)]    // the far corner: as the firmware, just short of the last point
    [InlineData(105, 55, 0.15)]      // the middle of the first cell: the four heights averaged
    [InlineData(115, 50, 0.25)]
    [InlineData(99.9, 55, 0)]        // outside the measured area the machine corrects nothing
    [InlineData(110, 60.01, 0)]
    public void Corrects_like_the_machine(double x, double y, double expected) =>
        Assert.Equal(expected, Map.OffsetAt(x, y), 0.0005);

    [Fact]
    public void Needs_every_point() =>
        Assert.Throws<ArgumentException>(() => new MeasuredHeightMap(new HeightMapArea(0, 0, 10, 10, 2, 2), [0, 0, double.NaN, 0]));

    [Fact]
    public void The_grid_of_a_start_lies_at_the_programs_corner()
    {
        var area = HeightMapArea.Of(new ToolpathBounds(5, 10, -2, 85, 70, 5), [-150, -170, -60], 4, 3);
        Assert.Equal(new HeightMapArea(-145, -160, 80, 60, 4, 3), area);
    }

    [Fact]
    public void The_grid_of_a_start_is_the_area_the_start_names_to_the_machine()
    {
        // The start writes thousandths, widened: the grid lies where the machine was sent, not where the program ends.
        var area = HeightMapArea.Of(new ToolpathBounds(5.0004, 10, -2, 85.0001, 70.032, 5), [0, 0, 0], 4, 3);

        Assert.Equal((5, 10), (area.OriginX, area.OriginY));
        Assert.Equal(80.001, area.Width, 9);
        Assert.Equal(60.032, area.Depth, 9);
    }
}

public class HeightMapCompensationTests
{
    /// <summary>
    /// Over 20 × 10 mm from work zero; the surface rises 0.01 mm per mm in X. As on the machine, the edges count as a
    /// thousandth of a cell inside: 0.0002 mm at X0, 0.1998 mm at X20.
    /// </summary>
    private static readonly MeasuredHeightMap Tilted = new(new HeightMapArea(100, 50, 20, 10, 2, 2), [0, 0.2, 0, 0.2]);

    /// <summary>Two cells side by side: 0 → 0.1 mm over the first, 0.1 → 0.3 mm over the second (a bend at X10).</summary>
    private static readonly MeasuredHeightMap Bent = new(new HeightMapArea(100, 50, 20, 10, 3, 2), [0, 0.1, 0.3, 0, 0.1, 0.3]);

    /// <summary>One cell with a single raised corner: flat along its edges, bent across it.</summary>
    private static readonly MeasuredHeightMap Twisted = new(new HeightMapArea(100, 50, 20, 10, 2, 2), [0, 0, 0, 0.4]);

    private static readonly double[] WorkZero = [100, 50, -40];

    private static string[] Apply(string program, int from, MeasuredHeightMap? map = null) =>
        HeightMapCompensation.Apply(GCodeEstimator.Analyze(program), from, map ?? Tilted, WorkZero).ToArray();

    [Fact]
    public void Splits_a_straight_cut_only_where_it_crosses_a_grid_line()
    {
        var lines = Apply("G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F600\nG1 X20 F800\nG1 Y10\nG1 X15 Y5\nG1 X40", 4, Bent);

        Assert.Equal(
        [
            "G1 X10 Y0 Z-0.9 F800", "G1 X20 Y0 Z-0.7002",     // the bend at X10
            "G1 X20 Y10 Z-0.7002",                              // along the edge: the height changes evenly
            "G1 X15 Y5 Z-0.8",                                  // inside one cell
            "G1 X20 Y5 Z-0.7002", "G1 X40 Y5 Z-1",             // leaves the measured area: nothing corrected there
        ], lines);
    }

    [Fact]
    public void Splits_a_cut_across_a_twisted_cell_until_it_follows_the_map()
    {
        var lines = Apply("G21 G90\nG0 X0 Y0 Z-1\nG1 X20 Y10 F300", 3, Twisted);

        Assert.Equal(10, lines.Length);                         // bends by 0.1 mm: √(0.1 / 0.001) pieces
        AssertFollows(Twisted, "G21 G90\nG0 X0 Y0 Z-1", lines);
    }

    [Fact]
    public void Keeps_the_other_words_of_a_line_before_its_move()
    {
        var lines = Apply("G21 G90\nG0 X0 Y0 Z5\nM3 S9000 G0 X20 (to the side)", 3);

        Assert.Equal(["M3 S9000", "G0 X20 Y0 Z5.1998"], lines);
    }

    [Fact]
    public void Splits_arcs_into_arcs_on_the_same_circle()
    {
        var lines = Apply("G21 G90\nG0 X0 Y5 Z-1\nG2 X10 Y5 I5 J0 F300\nG1 X0", 3);

        var arcs = lines[..^1];
        Assert.True(arcs.Length > 1);
        Assert.All(arcs, l => Assert.StartsWith("G2 ", l));
        Assert.EndsWith(" F300", arcs[0]);
        Assert.StartsWith("G2 X10 Y5 Z-0.9 ", arcs[^1]);
        Assert.Equal("G1 X0 Y5 Z-0.9998", lines[^1]);
        AssertFollows(Tilted, "G21 G90\nG0 X0 Y5 Z-1", lines);
    }

    [Fact]
    public void Follows_a_measured_map_within_the_tolerance()
    {
        var map = HeightMapReport.Read(MachineReply, new HeightMapArea(100, 50, 80.128, 179.303, 5, 5))!;
        const string Before = "G21 G90\nG0 X0 Y0 Z-1";
        var lines = HeightMapCompensation.Apply(GCodeEstimator.Analyze(
            Before + "\nG1 X80 Y100 F600\nG1 X10 Y170\nG1 X70 Y20\nG3 X40 Y50 I-30 J0\nG3 X40 Y120 I0 J35\nG2 X10 Y90 I0 J-30\nG1 X75 Y175"),
            3, map, WorkZero).ToArray();

        AssertFollows(map, Before, lines);
        Assert.InRange(lines.Length, 6, 120);
    }

    [Fact]
    public void Writes_absolute_pieces_in_the_programs_units_then_goes_back_to_incremental()
    {
        // 0.05 in = 1.27 mm: one piece, raised by 0.0127 mm = 0.0005 in.
        var lines = Apply("G20 G90\nG0 X0 Y0 Z0.2\nG91\nG1 X0.05 F10", 4);

        Assert.Equal(["G90", "G1 X0.05 Y0 Z0.2005 F10", "G91"], lines);
    }

    [Fact]
    public void Writes_inches_fine_enough_for_the_tolerance()
    {
        // X0.1234 in is 3.13436 mm, raised by 0.031344 mm = 0.001234 in: four decimals would be 0.0025 mm apart.
        var lines = Apply("G20 G90\nG0 X0 Y0 Z0.2\nG1 X0.1234 F10", 3);

        Assert.Equal(["G1 X0.1234 Y0 Z0.20123 F10"], lines);
    }

    [Theory]
    [InlineData("G0 Z15\nM5\nT2 M6")]   // lifted first
    [InlineData("M5\nT2 M6")]            // straight from the cut: the machine lifts by itself
    [InlineData("G28")]
    public void Names_no_height_the_program_did_not_name_after_the_machine_moved_by_itself(string lift)
    {
        // The machine stands at its clearance height then: a rapid written with the program's last height would dive.
        var lines = Apply($"G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F300\nG1 X5\n{lift}\nG0 X10 Y5\nG0 Z5\nG1 Z-1 F300", 4);

        var across = Array.IndexOf(lines, "G0 X10 Y5");
        Assert.True(across > 0, string.Join(" | ", lines));
        Assert.Equal(["G0 X10 Y5 Z5.1", "G1 X10 Y5 Z-0.9 F300"], lines[(across + 1)..]);
    }

    [Theory]
    [InlineData("G38.2 Z-10 F50")]                  // a probe move: its Z is how far to look, not where to cut
    [InlineData("G81 X5 Y5 Z-2 R1 F100")]           // a drilling cycle
    [InlineData("G0 Z5\nM495 X1 Y2 O3 F4")]         // a command with parameters of its own
    [InlineData("G53 G0 Z-2\nG53 G0 X-90 Y-40\nG1 Z-1")]   // cuts where X and Y are not known
    [InlineData("G28\nG0 Z5\nG1 Z-1")]
    [InlineData("G53 G0 Z-2\nG2 X10 Y0 Z-1 I5 J0")]         // an arc from a height that is not known
    public void Refuses_a_line_it_can_not_follow(string line) =>
        Assert.Throws<LocalizedException>(() => Apply($"G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F300\n{line}\nG1 X5", 4));

    [Fact]
    public void Leaves_moves_at_an_unknown_height_and_in_machine_coordinates_as_they_are()
    {
        var lines = Apply("G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F300\nG53 G0 Z-2\nG0 X10 Y5\nG1 Z-1\n", 4);

        Assert.Equal("G53 G0 Z-2", lines[0]);
        Assert.Equal("G0 X10 Y5", lines[1]);                     // up at a height the map doesn't reach
        Assert.Equal("G1 X10 Y5 Z-0.9", lines[2]);               // known again, not split: where it starts is not known
    }

    [Fact]
    public void States_the_modal_motion_of_a_line_left_as_it_is()
    {
        var lines = Apply("G21 G90\nG0 X0 Y0 Z5\nG53 Z-2\nX10", 3);
        Assert.Equal(["G0 G53 Z-2", "G0 X10"], lines);
    }

    [Theory]
    [InlineData("G92 X0")]
    [InlineData("G55")]
    [InlineData("G10 L2 P1 X0")]
    [InlineData("G90.1")]
    public void Refuses_a_program_that_moves_away_from_the_map(string change) =>
        Assert.Throws<LocalizedException>(() => Apply($"G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F300\n{change}\nG1 X5", 4));

    [Fact]
    public void Follows_an_upright_arc_in_straight_pieces()
    {
        // A lead-in down into the cut as CAM writes it: a quarter circle in the YZ plane (G19) around Y4 Z2, from
        // beside its centre to below it, then on in the XY plane.
        var lines = Apply("G21 G90\nG0 X5 Y5 Z2\nG19 G2 Y4 Z1 J-1 K0 F300\nG17 G1 X15", 3, Twisted);

        Assert.Equal("G19", lines[0]);
        var pieces = lines.Skip(1).TakeWhile(l => l.StartsWith("G1 ", StringComparison.Ordinal)).Select(GCodeLine.Parse).ToList();
        Assert.True(pieces.Count > 8, "the arc is followed in many short pieces");
        Assert.Equal(300, pieces[0]['F']);
        Assert.All(pieces, piece =>
        {
            var (x, y, z) = (piece['X']!.Value, piece['Y']!.Value, piece['Z']!.Value);
            var onArc = 2 - Math.Sqrt(Math.Max(0, 1 - (y - 4) * (y - 4)));
            Assert.Equal(5, x);
            Assert.InRange(y, 4, 5);
            Assert.Equal(onArc + HeightMapCompensation.OffsetAt(Twisted, new Point4(x, y, 0, 0), WorkZero), z, 3);
        });
        Assert.Equal((4, 1 + HeightMapCompensation.OffsetAt(Twisted, new Point4(5, 4, 0, 0), WorkZero)), (pieces[^1]['Y']!.Value, pieces[^1]['Z']!.Value));
        Assert.Equal("G17", lines[1 + pieces.Count]);
    }

    [Fact]
    public void Follows_an_upright_arc_in_the_other_plane_too()
    {
        // The ZX plane (G18): "G3" from beside the centre to below it is the short way down, as the machine turns it.
        var pieces = Apply("G21 G90\nG0 X6 Y5 Z2\nG18 G3 X5 Z1 I-1 K0 F300\nG17 G1 X15", 3, Twisted)
            .Skip(1).TakeWhile(l => l.StartsWith("G1 ", StringComparison.Ordinal)).Select(GCodeLine.Parse).ToList();

        Assert.True(pieces.Count > 8);
        Assert.All(pieces, piece =>
        {
            var (x, y, z) = (piece['X']!.Value, piece['Y']!.Value, piece['Z']!.Value);
            var onArc = 2 - Math.Sqrt(Math.Max(0, 1 - (x - 5) * (x - 5)));
            Assert.Equal(5, y);
            Assert.InRange(x, 5, 6);
            Assert.Equal(onArc + HeightMapCompensation.OffsetAt(Twisted, new Point4(x, y, 0, 0), WorkZero), z, 3);
        });
    }

    [Fact]
    public void Refuses_absolute_arc_centres_set_before_the_resume_line() =>
        Assert.Throws<LocalizedException>(() => Apply("G21 G90 G90.1\nG0 X0 Y0 Z5\nG1 Z-1 F300\nG1 X5", 4));

    private static readonly string[] MachineReply =
    [
        "  179.3030|   -0.2820    -0.2250    -0.1273    -0.0137     0.1090",
        "  134.4772|   -0.2426    -0.2184    -0.1945    -0.1461    -0.0879",
        "   89.6515|   -0.2219    -0.2195    -0.2199    -0.2242    -0.2332",
        "   44.8257|   -0.1484    -0.1797    -0.2078    -0.2547    -0.3242",
        "    0.0000|    0.0004    -0.0465    -0.0973    -0.1801    -0.2832",
        "           0.0000 20.0320 40.0640 60.0960 80.1280",
        "ok",
    ];

    /// <summary>
    /// Replays the pieces (absolute mm, cutting at Z−1) and checks the tool's height all along each one against Z−1
    /// raised by the map: within the tolerance, plus the rounding of the written numbers.
    /// </summary>
    private static void AssertFollows(MeasuredHeightMap map, string before, IEnumerable<string> lines)
    {
        var position = GCodeEstimator.Analyze(before).StateBefore(before.Split('\n').Length + 1).Position;
        var (x, y, z) = (position.X, position.Y, position.Z + HeightMapCompensation.OffsetAt(map, position, WorkZero));
        foreach (var text in lines)
        {
            var line = GCodeLine.Parse(text);
            var (x1, y1, z1) = (line['X']!.Value, line['Y']!.Value, line['Z']!.Value);
            var arc = line.Codes('G').FirstOrDefault() is var code and (2 or 3)
                ? (CentreX: x + line['I']!.Value, CentreY: y + line['J']!.Value, Clockwise: code == 2)
                : ((double, double, bool)?)null;
            for (var s = 1; s < 20; s++)
            {
                var t = s / 20.0;
                var (px, py) = arc is var (cx, cy, clockwise) ? OnArc(cx, cy, clockwise, x, y, x1, y1, t) : (x + (x1 - x) * t, y + (y1 - y) * t);
                var expected = -1 + map.OffsetAt(px + WorkZero[0], py + WorkZero[1]);
                Assert.True(Math.Abs(z + (z1 - z) * t - expected) <= HeightMapCompensation.ToleranceMm + 0.0002,
                    $"{text}: at {t:0.00} of the way the tool is at {z + (z1 - z) * t:0.0000}, the map says {expected:0.0000}");
            }
            (x, y, z) = (x1, y1, z1);
        }
    }

    private static (double X, double Y) OnArc(double cx, double cy, bool clockwise, double x0, double y0, double x1, double y1, double t)
    {
        var (a0, a1) = (Math.Atan2(y0 - cy, x0 - cx), Math.Atan2(y1 - cy, x1 - cx));
        var sweep = clockwise ? a0 - a1 : a1 - a0;
        sweep = ((sweep % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI);
        var angle = a0 + (clockwise ? -sweep : sweep) * t;
        var radius = Math.Sqrt((x0 - cx) * (x0 - cx) + (y0 - cy) * (y0 - cy));
        return (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
    }
}

public sealed class JobSnapshotHeightMapTests : IDisposable
{
    private readonly TempDataFolder _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void The_height_map_is_kept_with_the_snapshot_and_dropped_with_it()
    {
        var snapshots = new Recovery.JobSnapshotRepository(new AppDatabase(_data.Paths.HistoryDatabase));
        var map = new MeasuredHeightMap(new HeightMapArea(-150.5, -170, 80.128, 60, 3, 2), [0.0004, -0.05, -0.1, 0.02, 0.03, -0.2832]);
        var utc = new DateTime(2026, 12, 6, 21, 0, 0, DateTimeKind.Utc);

        snapshots.Save(new Recovery.JobSnapshot("m", "part.nc", "abc", 120, 900, [-150.5, -170, -60], true, utc, map, new ToolLength(3, 12.345)));
        var kept = snapshots.Get("m")!;
        Assert.Equal(map.Area, kept.HeightMap!.Area);
        Assert.Equal(map.Heights, kept.HeightMap.Heights);
        Assert.Equal(new ToolLength(3, 12.345), kept.Tool);

        snapshots.Save(new Recovery.JobSnapshot("m", "part.nc", "abc", 130, 900, [-150.5, -170, -60], false, utc));
        Assert.Null(snapshots.Get("m")!.HeightMap);
        Assert.Null(snapshots.Get("m")!.Tool);

        snapshots.Save(new Recovery.JobSnapshot("m", "part.nc", "abc", 140, 900, null, true, utc, map));
        snapshots.Delete("m");
        snapshots.Save(new Recovery.JobSnapshot("m", "part.nc", "abc", 1, 900, null, true, utc));
        Assert.Null(snapshots.Get("m")!.HeightMap);
    }
}
