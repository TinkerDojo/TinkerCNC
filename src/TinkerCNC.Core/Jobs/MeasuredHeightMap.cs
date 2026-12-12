namespace TinkerCNC.Jobs;

/// <summary>
/// Where auto leveling measured: <see cref="Columns"/> × <see cref="Rows"/> points spread evenly over
/// <see cref="Width"/> × <see cref="Depth"/> mm from the corner (<see cref="OriginX"/>, <see cref="OriginY"/>) in machine
/// coordinates. <c>M495</c> probes the grid from the program's corner (firmware, ATCHandler: <c>G0</c> to the corner,
/// then <c>G32 R1 X0 Y0 A B I J H</c>, which starts at the head's position).
/// </summary>
public sealed record HeightMapArea(double OriginX, double OriginY, double Width, double Depth, int Columns, int Rows)
{
    /// <summary>
    /// The grid of a start's auto leveling: the program's cutting area as the start names it to the machine
    /// (<see cref="JobStartPlan.AutomationArea"/>), seen from its work zero.
    /// </summary>
    /// <param name="workZero">Work zero in machine coordinates (X, Y, …).</param>
    public static HeightMapArea Of(GCode.ToolpathBounds program, double[] workZero, int columns, int rows)
    {
        var area = JobStartPlan.AutomationArea(program);
        return new(workZero[0] + area.MinX, workZero[1] + area.MinY, area.Width, area.Depth, columns, rows);
    }

    public int PointCount => Columns * Rows;

    /// <summary>Distance between two points in X.</summary>
    public double ColumnSpacing => Width / (Columns - 1);

    /// <summary>Distance between two points in Y.</summary>
    public double RowSpacing => Depth / (Rows - 1);
}

/// <summary>
/// A height map the machine measured (auto leveling): the surface's height at every point of the
/// <see cref="Area"/>, relative to the first point, row by row from the corner (index <c>column + Columns × row</c>).
/// While the map is on, the machine adds <see cref="OffsetAt"/> to the height of every move (firmware,
/// CartGridStrategy::doCompensation).
/// </summary>
public sealed class MeasuredHeightMap
{
    private readonly double[] _heights;

    /// <exception cref="ArgumentException">The heights don't fill the grid, or one of them is not a number.</exception>
    public MeasuredHeightMap(HeightMapArea area, IReadOnlyList<double> heights)
    {
        if (area.Columns < 2 || area.Rows < 2) throw new ArgumentException("A height map has at least 2 × 2 points.", nameof(area));
        if (area.Width <= 0 || area.Depth <= 0) throw new ArgumentException("A height map covers an area.", nameof(area));
        if (heights.Count != area.PointCount) throw new ArgumentException($"{area.PointCount} heights expected, got {heights.Count}.", nameof(heights));
        if (heights.Any(h => !double.IsFinite(h))) throw new ArgumentException("A point of the height map was not measured.", nameof(heights));
        Area = area;
        _heights = heights.ToArray();
    }

    public HeightMapArea Area { get; }

    /// <summary>The heights, row by row from the corner.</summary>
    public IReadOnlyList<double> Heights => _heights;

    /// <summary>The height measured at a point of the grid.</summary>
    public double HeightAt(int column, int row) => _heights[column + Area.Columns * row];

    /// <summary>How far the surface is off its first point at most (mm).</summary>
    public double LargestDeviation => _heights.Max(Math.Abs);

    /// <summary>
    /// What the machine adds to the height of a move ending at this machine position: the heights of the four
    /// surrounding points, interpolated (bilinear). Outside the measured area (more than 0.001 mm) it adds nothing.
    /// </summary>
    public double OffsetAt(double x, double y)
    {
        const double OutsideMm = 0.001;
        const double EdgeCells = 0.001; // as the firmware: the cell index stays below the last point
        var (area, columns, rows) = (Area, Area.Columns, Area.Rows);
        if (x < area.OriginX - OutsideMm || x > area.OriginX + area.Width + OutsideMm
            || y < area.OriginY - OutsideMm || y > area.OriginY + area.Depth + OutsideMm)
            return 0;

        var gridX = Math.Clamp((x - area.OriginX) / area.ColumnSpacing, EdgeCells, columns - 1 - EdgeCells);
        var gridY = Math.Clamp((y - area.OriginY) / area.RowSpacing, EdgeCells, rows - 1 - EdgeCells);
        var (column, row) = ((int)Math.Floor(gridX), (int)Math.Floor(gridY));
        var (ratioX, ratioY) = (gridX - column, gridY - row);
        var left = (1 - ratioY) * HeightAt(column, row) + ratioY * HeightAt(column, row + 1);
        var right = (1 - ratioY) * HeightAt(column + 1, row) + ratioY * HeightAt(column + 1, row + 1);
        return (1 - ratioX) * left + ratioX * right;
    }

    /// <summary>
    /// Where to end the straight pieces of a move from (x0, y0) to (x1, y1) (machine coordinates), as fractions of the
    /// way, the last one 1, so that pieces with the map's offsets at their ends stay within <paramref name="toleranceMm"/>
    /// of <see cref="OffsetAt"/> all along. Inside a cell the map is bilinear: along an X or Y line it changes evenly,
    /// so ending a piece where the move crosses a grid line is exact; across a cell it bends by the cell's twist
    /// (<c>h00 − h10 − h01 + h11</c>), at most <c>|twist| · Δu · Δv / 4</c> off a straight piece covering the fractions
    /// Δu, Δv of the cell, which more pieces bring down by their number squared. Outside the area nothing is
    /// corrected, so nothing is split there.
    /// </summary>
    public IReadOnlyList<double> PieceEnds(double x0, double y0, double x1, double y1, double toleranceMm)
    {
        var crossings = new SortedSet<double> { 1 };
        AddCrossings(crossings, x0, x1, Area.OriginX, Area.ColumnSpacing, Area.Columns);
        AddCrossings(crossings, y0, y1, Area.OriginY, Area.RowSpacing, Area.Rows);
        var ends = new List<double>();
        var from = 0.0;
        foreach (var to in crossings)
        {
            var pieces = PiecesForTwist(x0 + (x1 - x0) * (from + to) / 2, y0 + (y1 - y0) * (from + to) / 2,
                Math.Abs(x1 - x0) * (to - from), Math.Abs(y1 - y0) * (to - from), toleranceMm);
            for (var k = 1; k <= pieces; k++) ends.Add(k == pieces ? to : from + (to - from) * k / pieces);
            from = to;
        }
        return ends;
    }

    /// <summary>The fractions of the way from a to b at which it crosses a grid line (start and end left out).</summary>
    private static void AddCrossings(SortedSet<double> crossings, double a, double b, double origin, double spacing, int lines)
    {
        const double Epsilon = 1e-9;
        if (Math.Abs(b - a) < Epsilon) return;
        for (var k = 0; k < lines; k++)
            if ((origin + k * spacing - a) / (b - a) is var t and > Epsilon and < 1 - Epsilon)
                crossings.Add(t);
    }

    /// <summary>How many pieces a straight move of width × depth mm in the cell around (x, y) needs for its twist.</summary>
    private int PiecesForTwist(double x, double y, double width, double depth, double toleranceMm)
    {
        if (!Inside(x, y)) return 1;
        var column = Math.Clamp((int)Math.Floor((x - Area.OriginX) / Area.ColumnSpacing), 0, Area.Columns - 2);
        var row = Math.Clamp((int)Math.Floor((y - Area.OriginY) / Area.RowSpacing), 0, Area.Rows - 2);
        var twist = HeightAt(column, row) - HeightAt(column + 1, row) - HeightAt(column, row + 1) + HeightAt(column + 1, row + 1);
        var bend = Math.Abs(twist) * (width / Area.ColumnSpacing) * (depth / Area.RowSpacing) / 4;
        return bend <= toleranceMm ? 1 : (int)Math.Ceiling(Math.Sqrt(bend / toleranceMm));
    }

    private bool Inside(double x, double y) =>
        x >= Area.OriginX && x <= Area.OriginX + Area.Width && y >= Area.OriginY && y <= Area.OriginY + Area.Depth;
}
