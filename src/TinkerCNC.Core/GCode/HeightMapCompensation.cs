using System.Globalization;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;

namespace TinkerCNC.GCode;

/// <summary>
/// Works a height map into a program, so it cuts as if the machine followed the map itself. Used when the machine has
/// lost the map (switched off) and can't be given it back (<see cref="HeightMap.Show"/>); the machine's own map must
/// then be off (<see cref="HeightMap.Clear"/>), or the heights would be corrected twice.
/// <para>
/// Every move is split into pieces whose ends are raised by <see cref="MeasuredHeightMap.OffsetAt"/>, only as finely
/// as the map needs, so the cut stays within <see cref="ToleranceMm"/> of the map all along: a straight move where it
/// crosses a grid line, and across a cell whose corners twist (<see cref="MeasuredHeightMap.PieceEnds"/>); an arc into
/// shorter arcs (<c>G2</c>/<c>G3</c> with their own centre), halved until the map along each one is straight enough.
/// The machine still draws the arcs itself, so their path is unchanged. An arc that stands upright (<c>G18</c>,
/// <c>G19</c>: a lead-in down into the cut) is written as straight pieces along it instead, as closely as the
/// machine would draw it (<see cref="ArcMotion.UprightChordToleranceMm"/>). Moves outside the measured area, and moves
/// within one cell along X or Y, stay one piece. (The machine with its map on corrects the ends of 5 mm pieces,
/// <c>mm_per_line_segment</c>: this follows the map at least as closely.)
/// </para>
/// <para>
/// A piece is written with X, Y and Z in the program's units and absolute coordinates (switching back to incremental
/// moves after it when the program uses them); the move's feed goes on its first piece (the firmware takes an
/// <c>F</c> for the rate of its line's motion mode, and a line that begins with one for a <c>G1</c>), the other words of its line
/// go on a line of their own before it, comments are dropped. Lines without a move stay as they are.
/// </para>
/// <para>
/// A piece names all three axes, so it is written only where the program's position is known
/// (<see cref="ProgramPoint.UnknownAxes"/>: not after a move in machine coordinates, a tool change or <c>G28</c>, until
/// the program names the axis again). A straight move whose start is not known goes straight to its end. A move that
/// ends at an unknown height is left as it is: the machine is up at a height of its own there, which the map doesn't
/// reach. What can't be followed is refused instead of being left to cut beside the map: a cutting move at a known
/// height whose X or Y is not known, an arc whose start is not known, and a line with X, Y or Z words beside a
/// command this walk does not know (a probe move, a drilling cycle, an <c>M</c> command with parameters), which
/// means something else by them than a move there.
/// </para>
/// </summary>
public static class HeightMapCompensation
{
    /// <summary>How far the cut may stray from the map between the ends of a piece (mm).</summary>
    public const double ToleranceMm = 0.001;

    /// <summary>Points of an arc piece at which the map is compared with the straight change of height.</summary>
    private const int ArcSamples = 8;

    /// <summary>How often an arc is halved at most (2^10 pieces).</summary>
    private const int MaxArcHalvings = 10;

    /// <summary>The words of a move: replaced by the written pieces.</summary>
    private static readonly HashSet<char> MoveLetters = ['X', 'Y', 'Z', 'A', 'I', 'J', 'K', 'R', 'P', 'F'];

    private static readonly HashSet<int> MotionCodes = [0, 1, 2, 3];

    /// <summary>The <c>G</c> commands a line may carry beside a move that <see cref="GCodeEstimator.Walk"/> follows.</summary>
    private static readonly HashSet<double> FollowedBesideAMove = [0, 1, 2, 3, 17, 18, 19, 20, 21, 54, 55, 56, 57, 58, 59, 90, 91, 91.1, 94];

    /// <summary>The <c>M</c> commands that take none of a line's axis words (spindle, air).</summary>
    private static readonly HashSet<double> SwitchesBesideAMove = [3, 4, 5, 7, 8, 9];

    private static readonly char[] Across = ['X', 'Y'];

    private static readonly char[] Linear = ['X', 'Y', 'Z'];

    /// <summary>Decimals of a written length: 0.0001 mm, or 0.00001 in (a quarter of a micrometre).</summary>
    private const string MillimetreFormat = "0.####", InchFormat = "0.#####";

    /// <summary><c>G90.1</c>: arc centres in absolute coordinates; the pieces give theirs relative to their start.</summary>
    private const double AbsoluteArcCentres = 90.1;

    /// <summary>The program's lines from <paramref name="fromLine"/> (1-based) to the end, following the map.</summary>
    /// <param name="workZero">Work zero in machine coordinates (X, Y, …), where the program's X0 Y0 lies on the map.</param>
    /// <exception cref="LocalizedException">
    /// A line from there on changes where the program lies on the machine (<c>G92</c>, <c>G10</c>, another work offset),
    /// moves by a command not known here, cuts where the tool's position is not known, or the program gives arc
    /// centres absolute (<c>G90.1</c>): the map can't be worked in.
    /// </exception>
    public static IReadOnlyList<string> Apply(GCodeAnalysis program, int fromLine, MeasuredHeightMap map, double[] workZero)
    {
        var leveling = new Leveling(map, workZero);
        var lines = new List<string>();
        var workOffset = program.StateBefore(fromLine).Modal.WorkOffset;
        var absoluteCentres = false;
        foreach (var walked in GCodeEstimator.Walk(program.Lines, program.Metadata))
        {
            absoluteCentres |= walked.Line.Words.Any(w => w.Letter == 'G' && w.Value == AbsoluteArcCentres);
            if (walked.Number < fromLine) continue;
            if (absoluteCentres || !Placeable(walked, workOffset) || !Followable(walked))
                throw new LocalizedException(CoreTexts.Of("Resume.HeightMapUnsupported", walked.Number));
            lines.AddRange(Rewrite(walked, leveling));
        }
        return lines;
    }

    /// <summary>How much the map raises the tool at this point of the program (work coordinates, mm).</summary>
    public static double OffsetAt(MeasuredHeightMap map, Point4 work, double[] workZero) =>
        map.OffsetAt(work.X + workZero[0], work.Y + workZero[1]);

    /// <summary>The map and where the program's X0 Y0 lies on it.</summary>
    private sealed record Leveling(MeasuredHeightMap Map, double[] WorkZero)
    {
        public double OffsetAt(Point4 work) => HeightMapCompensation.OffsetAt(Map, work, WorkZero);

        public IReadOnlyList<double> LinePieceEnds(Point4 from, Point4 to) =>
            Map.PieceEnds(from.X + WorkZero[0], from.Y + WorkZero[1], to.X + WorkZero[0], to.Y + WorkZero[1], ToleranceMm);
    }

    private static bool Placeable(WalkedLine walked, int workOffset)
    {
        var codes = walked.Line.Codes('G').ToHashSet();
        return !codes.Contains(92) && !codes.Contains(10) && walked.Modal.WorkOffset == workOffset;
    }

    /// <summary>Whether the line's move, if it has one, is a move the pieces can stand for, from and to places that are known.</summary>
    private static bool Followable(WalkedLine walked)
    {
        if (walked.Step.Path.Count == 0) return true;
        var understood = walked.Line.Words.All(w =>
            (w.Letter != 'G' || FollowedBesideAMove.Contains(w.Value)) && (w.Letter != 'M' || SwitchesBesideAMove.Contains(w.Value)));
        var endsAtKnownHeight = !walked.UnknownAfter.Contains('Z');
        var cutsBesideTheMap = walked.Step.FeedMove && endsAtKnownHeight && walked.UnknownAfter.Overlaps(Across);
        var curved = walked.Step.Arc is not null || walked.Step.Path.Count > 1; // an upright arc is known by its chords
        var arcFromNowhere = curved && endsAtKnownHeight && walked.UnknownBefore.Overlaps(Linear);
        return understood && !cutsBesideTheMap && !arcFromNowhere;
    }

    private static IEnumerable<string> Rewrite(WalkedLine walked, Leveling leveling)
    {
        var (step, modal) = (walked.Step, walked.Modal);
        var moves = step.Path.Count > 0 && !step.PositionLost;
        var startKnown = !walked.UnknownBefore.Overlaps(Linear);
        if (!moves || walked.UnknownAfter.Overlaps(Linear)) return [Explicit(walked)];

        var pieces = step.Arc is { } arc ? ArcPieces(walked, arc, leveling) : LinePieces(walked, startKnown, leveling);
        List<string> lines = OtherWords(walked.Line) is { Length: > 0 } other ? [other] : [];
        lines.AddRange(modal.Absolute ? pieces : ["G90", .. pieces, "G91"]);
        return lines;
    }

    /// <summary>
    /// <c>G0</c>/<c>G1</c> to the end of every piece of the move's way: a straight move is one stretch, an upright arc
    /// the chords it is followed with. A move from a place that is not known goes straight to its end.
    /// </summary>
    private static IEnumerable<string> LinePieces(WalkedLine walked, bool startKnown, Leveling leveling)
    {
        var code = walked.Step.FeedMove ? "G1" : "G0";
        var feed = Feed(walked);
        var from = walked.Start;
        foreach (var to in walked.Step.Path)
        {
            foreach (var t in startKnown ? leveling.LinePieceEnds(from, to) : [1])
            {
                var point = t >= 1 ? to : Lerp(from, to, t);
                yield return $"{code} {Coordinates(walked, point, leveling)}{feed}";
                feed = "";
            }
            from = to;
        }
    }

    /// <summary><c>G2</c>/<c>G3</c> along the same circle to the end of every piece, its centre given from the piece's start.</summary>
    private static IEnumerable<string> ArcPieces(WalkedLine walked, ArcGeometry arc, Leveling leveling)
    {
        var (start, end) = (walked.Start, walked.Step.EndPosition);
        var scale = walked.Modal.UnitScale;
        var feed = Feed(walked);
        var from = start;
        foreach (var t in ArcPieceEnds(arc, start, end, leveling))
        {
            var point = t >= 1 ? end : arc.PointAt(t, start, end);
            var centre = $" I{Length(arc.CentreX - from.X, scale)} J{Length(arc.CentreY - from.Y, scale)}";
            yield return $"G{walked.Modal.MotionCode} {Coordinates(walked, point, leveling)}{centre}{feed}";
            (from, feed) = (point, "");
        }
    }

    /// <summary>The ends of the arc's pieces (fractions of its sweep), halving a piece while the map bends along it.</summary>
    private static List<double> ArcPieceEnds(ArcGeometry arc, Point4 start, Point4 end, Leveling leveling)
    {
        var ends = new List<double>();
        double Offset(double t) => leveling.OffsetAt(arc.PointAt(t, start, end));

        bool Bends(double a, double b)
        {
            var (offsetA, offsetB) = (Offset(a), Offset(b));
            return Enumerable.Range(1, ArcSamples - 1).Any(s =>
                Math.Abs(Offset(a + (b - a) * s / ArcSamples) - (offsetA + (offsetB - offsetA) * s / ArcSamples)) > ToleranceMm);
        }

        void Split(double a, double b, int halvings)
        {
            if (halvings < MaxArcHalvings && Bends(a, b))
            {
                var middle = (a + b) / 2;
                Split(a, middle, halvings + 1);
                Split(middle, b, halvings + 1);
            }
            else ends.Add(b);
        }

        Split(0, 1, 0);
        return ends;
    }

    /// <summary>X Y Z (and A when the move turns it) of a piece's end, Z raised by the map, in the program's units.</summary>
    private static string Coordinates(WalkedLine walked, Point4 point, Leveling leveling)
    {
        var scale = walked.Modal.UnitScale;
        var z = point.Z + leveling.OffsetAt(point);
        var withA = walked.Line.Has('A') || walked.Start.A != walked.Step.EndPosition.A;
        return $"X{Length(point.X, scale)} Y{Length(point.Y, scale)} Z{Length(z, scale)}" + (withA ? $" A{N(point.A)}" : "");
    }

    private static string Feed(WalkedLine walked) => walked.Line['F'] is { } f ? $" F{N(f)}" : "";

    /// <summary>
    /// The line as it is, with its motion mode written out when it moves by the modal one: the pieces before it have
    /// left the machine in the mode of the last piece, which may not be the program's.
    /// </summary>
    private static string Explicit(WalkedLine walked)
    {
        var moves = walked.Step.Path.Count > 0 || walked.Step.PositionLost;
        return moves && !walked.Line.Codes('G').Any(MotionCodes.Contains) ? $"G{walked.Modal.MotionCode} {walked.Text}" : walked.Text;
    }

    /// <summary>The line's words that are not part of its move (modes, spindle, …), in their order.</summary>
    private static string OtherWords(GCodeLine line) => string.Join(' ', line.Words
        .Where(w => !MoveLetters.Contains(w.Letter) && !(w.Letter == 'G' && MotionCodes.Contains((int)w.Value) && w.Value == Math.Floor(w.Value)))
        .Select(w => $"{w.Letter}{N(w.Value)}"));

    private static Point4 Lerp(Point4 a, Point4 b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.A + (b.A - a.A) * t);

    /// <summary>A length (mm) in the program's units.</summary>
    private static string Length(double millimetres, double unitScale) =>
        (millimetres / unitScale).ToString(unitScale == 1 ? MillimetreFormat : InchFormat, CultureInfo.InvariantCulture);

    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
