namespace TinkerCNC.GCode;

public readonly record struct Point4(double X, double Y, double Z, double A)
{
    private static readonly Dictionary<char, (Func<Point4, double> Get, Func<Point4, double, Point4> With)> Axes = new()
    {
        ['X'] = (p => p.X, (p, v) => p with { X = v }),
        ['Y'] = (p => p.Y, (p, v) => p with { Y = v }),
        ['Z'] = (p => p.Z, (p, v) => p with { Z = v }),
        ['A'] = (p => p.A, (p, v) => p with { A = v }),
    };

    /// <summary>The coordinate along an axis named by its letter.</summary>
    public double this[char axis] => Axes[axis].Get(this);

    /// <summary>This point with another coordinate along the axis of that letter.</summary>
    public Point4 With(char axis, double value) => Axes[axis].With(this, value);

    public double DistanceTo(Point4 other) =>
        Math.Sqrt(Sq(other.X - X) + Sq(other.Y - Y) + Sq(other.Z - Z) + Sq(other.A - A));

    /// <summary>
    /// Where this tool position lies on the part. The A axis turns the part about the machine's X axis, so a tool at
    /// (Y, Z) touches the point that sits at angle −A in the part's own frame; without rotation it is (X, Y, Z).
    /// Inferred: the rotation direction of a positive A move is assumed, not taken from the firmware.
    /// </summary>
    public Point3 OnPart()
    {
        if (A == 0) return new Point3(X, Y, Z);
        var radians = -A * Math.PI / 180;
        var (sin, cos) = Math.SinCos(radians);
        return new Point3(X, Y * cos - Z * sin, Y * sin + Z * cos);
    }

    private static double Sq(double v) => v * v;
}

public readonly record struct Point3(double X, double Y, double Z);

/// <summary>A modal motion mode (G0–G3): how long a move to a target takes and which points it passes.</summary>
internal interface IMotionMode
{
    /// <summary>G1/G2/G3: the moves whose line the firmware reports while they run (block <c>is_g123</c>).</summary>
    bool IsFeed { get; }

    double Seconds(EstimatorState state, GCodeLine line, Point4 target);

    /// <summary>Points the move passes through after its start, ending at <paramref name="target"/>.</summary>
    IReadOnlyList<Point4> Path(EstimatorState state, GCodeLine line, Point4 target) => [target];

    /// <summary>The arc the move follows; null for a straight move.</summary>
    ArcGeometry? Arc(EstimatorState state, GCodeLine line, Point4 target) => null;
}

internal static class MotionModes
{
    public static readonly IMotionMode Rapid = new RapidMotion();
    public static readonly IMotionMode Linear = new LinearMotion();
    public static readonly IMotionMode ArcClockwise = new ArcMotion(clockwise: true);
    public static readonly IMotionMode ArcCounterClockwise = new ArcMotion(clockwise: false);

    public static double Seconds(double distanceMm, double feedMmPerMin) =>
        feedMmPerMin > 0 ? distanceMm / feedMmPerMin * 60 : 0;
}

/// <summary>G0 at the machine's rapid rate (acceleration is ignored).</summary>
internal sealed class RapidMotion : IMotionMode
{
    public bool IsFeed => false;

    public double Seconds(EstimatorState state, GCodeLine line, Point4 target) =>
        MotionModes.Seconds(state.Position.DistanceTo(target), state.Settings.RapidFeedMmPerMin);
}

/// <summary>G1 at the programmed feed.</summary>
internal sealed class LinearMotion : IMotionMode
{
    public bool IsFeed => true;

    public double Seconds(EstimatorState state, GCodeLine line, Point4 target) =>
        MotionModes.Seconds(state.Position.DistanceTo(target), state.EffectiveFeed);
}

/// <summary>
/// The plane an arc lies in (<c>G17</c>, <c>G18</c>, <c>G19</c>): its two axes with the letters of their centre
/// offsets, and the axis it climbs along (a helix). The firmware takes the <c>G18</c> plane as X then Z and turns its
/// arcs the other way round to make up for that order (Robot, select_plane and append_arc).
/// </summary>
internal sealed record ArcPlane(char First, char FirstOffset, char Second, char SecondOffset, char Along, bool Mirrored)
{
    private static readonly Dictionary<int, ArcPlane> Planes = new()
    {
        [17] = new('X', 'I', 'Y', 'J', 'Z', false),
        [18] = new('X', 'I', 'Z', 'K', 'Y', true),
        [19] = new('Y', 'J', 'Z', 'K', 'X', false),
    };

    public static ArcPlane Of(int code) => Planes.GetValueOrDefault(code, Planes[ModalState.Default.Plane]);

    /// <summary>The XY plane, where the tool stays at one height (or climbs evenly) and the arc can be told as one.</summary>
    public bool LiesFlat => Along == 'Z';
}

/// <summary>
/// G2/G3 in the plane in force, with centre offsets (I/J/K) or an R radius; the move along the third axis (a helix)
/// and A are interpolated. An arc in the XY plane is known by its geometry (<see cref="ArcGeometry"/>); one that
/// stands upright (a lead-in in the ZX or YZ plane) is known by the chords it is followed with, fine enough to cut
/// along (<see cref="UprightChordToleranceMm"/>).
/// </summary>
internal sealed class ArcMotion(bool clockwise) : IMotionMode
{
    /// <summary>Largest angle drawn as one chord.</summary>
    private const double MaxChordRadians = Math.PI / 36; // 5°

    /// <summary>How far a chord of an upright arc may lie off the arc (mm): the firmware draws arcs within 0.002 mm.</summary>
    public const double UprightChordToleranceMm = 0.001;

    public bool IsFeed => true;

    public ArcGeometry? Arc(EstimatorState state, GCodeLine line, Point4 target) =>
        TurnOf(state, line, target) is { Plane.LiesFlat: true } turn
            ? new ArcGeometry(turn.Centre0, turn.Centre1, turn.Radius, turn.StartAngle, turn.Sweep)
            : null;

    public double Seconds(EstimatorState state, GCodeLine line, Point4 target)
    {
        var start = state.Position;
        var plane = ArcPlane.Of(state.Plane);
        var sweepLength = TurnOf(state, line, target) is { } turn
            ? turn.Radius * Math.Abs(turn.Sweep)
            : Math.Sqrt(Math.Pow(target[plane.First] - start[plane.First], 2) + Math.Pow(target[plane.Second] - start[plane.Second], 2));
        var length = Math.Sqrt(sweepLength * sweepLength + Math.Pow(target[plane.Along] - start[plane.Along], 2));
        return MotionModes.Seconds(length, state.EffectiveFeed);
    }

    public IReadOnlyList<Point4> Path(EstimatorState state, GCodeLine line, Point4 target)
    {
        if (TurnOf(state, line, target) is not { } turn) return [target];
        var start = state.Position;
        var chords = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn.Sweep) / turn.ChordRadians));
        return Enumerable.Range(1, chords)
            .Select(k => k == chords ? target : turn.PointAt((double)k / chords, start, target))
            .ToList();
    }

    /// <summary>The way round the centre in the arc's plane; <see cref="Sweep"/> is signed (negative = clockwise in the order of the plane's axes).</summary>
    private sealed record Turn(ArcPlane Plane, double Centre0, double Centre1, double Radius, double StartAngle, double Sweep)
    {
        /// <summary>The angle one chord may span: 5° for drawing, less where an upright arc needs it to stay within its tolerance.</summary>
        public double ChordRadians => Plane.LiesFlat
            ? MaxChordRadians
            : Math.Min(MaxChordRadians, 2 * Math.Acos(Math.Clamp(1 - UprightChordToleranceMm / Radius, 0, 1)));

        /// <summary>The point at that fraction of the way: on the circle in the plane, the other axes in step.</summary>
        public Point4 PointAt(double fraction, Point4 start, Point4 end)
        {
            var angle = StartAngle + Sweep * fraction;
            var inStep = new Point4(
                start.X + (end.X - start.X) * fraction, start.Y + (end.Y - start.Y) * fraction,
                start.Z + (end.Z - start.Z) * fraction, start.A + (end.A - start.A) * fraction);
            return inStep.With(Plane.First, Centre0 + Radius * Math.Cos(angle)).With(Plane.Second, Centre1 + Radius * Math.Sin(angle));
        }
    }

    /// <summary>The arc's way round its centre, or null for a degenerate arc (zero radius), which moves in a straight line.</summary>
    private Turn? TurnOf(EstimatorState state, GCodeLine line, Point4 target)
    {
        var plane = ArcPlane.Of(state.Plane);
        var start = state.Position;
        var (s0, s1, t0, t1) = (start[plane.First], start[plane.Second], target[plane.First], target[plane.Second]);
        var (i, j) = line.Has('R')
            ? CentreOfRadius(t0 - s0, t1 - s1, line['R']!.Value * state.UnitScale)
            : ((line[plane.FirstOffset] ?? 0) * state.UnitScale, (line[plane.SecondOffset] ?? 0) * state.UnitScale);
        var radius = Math.Sqrt(i * i + j * j);
        if (radius < 1e-9) return null;

        var (c0, c1) = (s0 + i, s1 + j);
        var a0 = Math.Atan2(s1 - c1, s0 - c0);
        var a1 = Math.Atan2(t1 - c1, t0 - c0);
        var turnsClockwise = clockwise != plane.Mirrored;
        var sweep = turnsClockwise ? a0 - a1 : a1 - a0;
        sweep = ((sweep % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI);
        if (sweep < 1e-9) sweep = 2 * Math.PI; // equal start and end: full circle
        return new Turn(plane, c0, c1, radius, a0, turnsClockwise ? -sweep : sweep);
    }

    /// <summary>
    /// Centre offset of an R-format arc from its start, as Grbl's gc_execute_line computes it: the centre lies on the
    /// chord's perpendicular bisector, on the side given by the direction; a negative R selects the arc larger than
    /// 180°. <paramref name="x"/> and <paramref name="y"/> are the way to the end along the plane's two axes.
    /// </summary>
    private (double I, double J) CentreOfRadius(double x, double y, double r)
    {
        var chord = Math.Sqrt(x * x + y * y);
        if (chord < 1e-9) return (0, 0);
        var h = -Math.Sqrt(Math.Max(0, 4 * r * r - chord * chord)) / chord;
        if (!clockwise) h = -h;
        if (r < 0) h = -h;
        return (0.5 * (x - y * h), 0.5 * (y + x * h));
    }
}

/// <summary>An arc in the XY plane (work coordinates, mm); Z and A change in step with the angle (helical).</summary>
/// <param name="Sweep">Signed angle from the start to the end (negative = clockwise).</param>
internal sealed record ArcGeometry(double CentreX, double CentreY, double Radius, double StartAngle, double Sweep)
{
    /// <summary>
    /// Where the arc is farthest out along X or Y between its ends (it passes 0°, 90°, 180° or 270° there), as
    /// fractions of the way: with its ends, these points bound it.
    /// </summary>
    public IEnumerable<double> OutermostFractions()
    {
        const double Quarter = Math.PI / 2;
        var (from, to) = Sweep > 0 ? (StartAngle, StartAngle + Sweep) : (StartAngle + Sweep, StartAngle);
        for (var k = Math.Floor(from / Quarter) + 1; k * Quarter < to; k++)
            yield return (k * Quarter - StartAngle) / Sweep;
    }

    /// <summary>The point at that fraction of the way (0 the start, 1 the end).</summary>
    public Point4 PointAt(double fraction, Point4 start, Point4 end)
    {
        var angle = StartAngle + Sweep * fraction;
        return new Point4(
            CentreX + Radius * Math.Cos(angle),
            CentreY + Radius * Math.Sin(angle),
            start.Z + (end.Z - start.Z) * fraction,
            start.A + (end.A - start.A) * fraction);
    }
}
