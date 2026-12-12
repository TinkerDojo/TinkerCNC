using TinkerCNC.GCode;

namespace TinkerCNC.Tests;

public class ToolpathTests
{
    private static (double X, double Y, double Z) Point(Toolpath path, int k) =>
        (path.Positions[3 * k], path.Positions[3 * k + 1], path.Positions[3 * k + 2]);

    [Fact]
    public void First_move_and_moves_after_a_tool_change_start_unknown()
    {
        var path = GCodeEstimator.Analyze("G0 Z5\nG0 X10\nG1 Z-1 F300\nM6 T2\nG0 X20\nG1 Y5").Toolpath;

        Assert.Equal([ToolpathMove.Jump, ToolpathMove.Rapid, ToolpathMove.Feed, ToolpathMove.Jump, ToolpathMove.Feed], path.Moves);
        Assert.Equal([1, 2, 3, 5, 6], path.Lines);
        Assert.Equal((20, 0, -1), Point(path, 3));
    }

    [Fact]
    public void Arcs_are_split_into_chords_on_the_circle()
    {
        var path = GCodeEstimator.Analyze("G0 X10 Y0\nG1 Z0 F600\nG2 X10 Y0 I-10 J0").Toolpath;

        var arc = Enumerable.Range(0, path.Count).Where(k => path.Lines[k] == 3).ToList();
        Assert.Equal(72, arc.Count); // full circle in 5° chords
        Assert.All(arc, k =>
        {
            var (x, y, _) = Point(path, k);
            Assert.Equal(10, Math.Sqrt(x * x + y * y), 3);
        });
        Assert.True(Point(path, arc[0]).Y < 0); // clockwise from (10, 0) goes down first
        Assert.Equal((10, 0, 0), Point(path, arc[^1]));
    }

    [Fact]
    public void An_arc_in_the_YZ_plane_stays_in_that_plane()
    {
        // A lead-in as CAM writes it (G19): a quarter circle around Y184.824 Z2.818, from beside the centre to below it.
        var analysis = GCodeEstimator.Analyze("G0 X67.217 Y185.142 Z2.818\nG19 G2 Y184.824 Z2.5 J-0.318 K0. F1000");
        var path = analysis.Toolpath;

        var arc = Enumerable.Range(0, path.Count).Where(k => path.Lines[k] == 2).ToList();
        Assert.All(arc, k =>
        {
            var (x, y, z) = Point(path, k);
            Assert.Equal(67.217, x, 3);
            Assert.Equal(0.318, Math.Sqrt((y - 184.824) * (y - 184.824) + (z - 2.818) * (z - 2.818)), 3);
            Assert.InRange(z, 2.5 - 1e-3, 2.818 + 1e-3);
        });
        var end = Point(path, arc[^1]); // the toolpath keeps single precision
        Assert.Equal((184.824, 2.5), (Math.Round(end.Y, 3), Math.Round(end.Z, 3)));
        Assert.Equal(Math.PI * 0.318 / 2 / 1000 * 60, analysis.Times.Seconds[1], 3);
    }

    [Fact]
    public void An_arc_in_the_ZX_plane_turns_as_the_machine_turns_it()
    {
        // "G18 G3" from beside its centre (X73.212 Z-1.083) to below it is the quarter down into the cut, not three
        // quarters over the top: the firmware takes this plane as X then Z and turns the other way round.
        var analysis = GCodeEstimator.Analyze("G0 X73.529 Y10 Z-1.083\nG18 G3 X73.212 Z-1.4 I-0.317 K0. F1000");
        var path = analysis.Toolpath;

        var arc = Enumerable.Range(0, path.Count).Where(k => path.Lines[k] == 2).ToList();
        Assert.All(arc, k =>
        {
            var (x, y, z) = Point(path, k);
            Assert.Equal(10, y, 3);
            Assert.Equal(0.317, Math.Sqrt((x - 73.212) * (x - 73.212) + (z + 1.083) * (z + 1.083)), 3);
            Assert.InRange(z, -1.4 - 1e-3, -1.083 + 1e-3);
        });
        Assert.Equal(Math.PI * 0.317 / 2 / 1000 * 60, analysis.Times.Seconds[1], 3);
    }

    [Fact]
    public void Radius_arcs_find_their_centre()
    {
        var analysis = GCodeEstimator.Analyze("G0 X0 Y0\nG1 Z0 F600\nG2 X10 Y10 R10");
        var path = analysis.Toolpath;

        var arc = Enumerable.Range(0, path.Count).Where(k => path.Lines[k] == 3).ToList();
        Assert.Equal(18, arc.Count); // quarter circle around (10, 0)
        Assert.All(arc, k =>
        {
            var (x, y, _) = Point(path, k);
            Assert.Equal(10, Math.Sqrt((x - 10) * (x - 10) + y * y), 3);
        });
        Assert.Equal(Math.PI * 10 / 2 / 600 * 60, analysis.Times.Seconds[2], 3);
    }

    [Fact]
    public void G92_breaks_the_line()
    {
        var path = GCodeEstimator.Analyze("G0 X0\nG1 X10 F600\nG92 X0\nG1 X5").Toolpath;

        Assert.Equal([ToolpathMove.Jump, ToolpathMove.Feed, ToolpathMove.Jump, ToolpathMove.Feed], path.Moves);
        Assert.Equal((0, 0, 0), Point(path, 2));
        Assert.Equal((5, 0, 0), Point(path, 3));
    }

    [Fact]
    public void Rotary_moves_are_drawn_on_the_part()
    {
        var path = GCodeEstimator.Analyze("G0 X0 Y0 Z10 A0\nG1 A90 F600").Toolpath;

        var (x, y, z) = Point(path, path.Count - 1);
        Assert.Equal(0, x, 3);
        Assert.Equal(10, y, 3);  // the tool above the axis touches the side the part turned away from
        Assert.Equal(0, z, 3);
    }
}
