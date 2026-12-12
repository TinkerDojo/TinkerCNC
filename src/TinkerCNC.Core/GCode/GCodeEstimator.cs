namespace TinkerCNC.GCode;

/// <summary>Machine assumptions for the time estimate.</summary>
/// <param name="RapidFeedMmPerMin">G0 rate; the file's <c>;@MKR|MAXFEEDRATE</c> is used when present.</param>
/// <param name="ToolChangeSeconds">Time added for each M6 (automatic tool change).</param>
/// <param name="DefaultFeedMmPerMin">Feed used until the program sets one.</param>
public sealed record EstimatorSettings(
    double RapidFeedMmPerMin = 3000,
    double ToolChangeSeconds = 30,
    double DefaultFeedMmPerMin = 1000)
{
    public static readonly EstimatorSettings Default = new();
}

/// <summary>Modal machine state while walking through the program.</summary>
internal sealed class EstimatorState(EstimatorSettings settings)
{
    public EstimatorSettings Settings { get; } = settings;
    public Point4 Position { get; set; }
    public bool Absolute { get; set; } = true;
    public double UnitScale { get; set; } = 1;

    /// <summary>The rate of the cutting moves (<c>G1</c> to <c>G3</c>), as an <c>F</c> word last set it; 0 before any.</summary>
    public double FeedMmPerMin { get; private set; }

    /// <summary>
    /// The rate of the rapid moves (<c>G0</c>), as an <c>F</c> word on a rapid line last set it; 0 before any. The
    /// firmware keeps it apart from the cutting feed (Robot: seek rate and feed rate), so it never becomes one.
    /// </summary>
    public double RapidMmPerMin { get; private set; }

    /// <summary>How the tool in the spindle has gone down at feed so far; null before it has.</summary>
    public Descents? Descents { get; set; }

    public IMotionMode Motion { get; set; } = MotionModes.Rapid;
    public int MotionCode { get; set; }
    public int Plane { get; set; } = ModalState.Default.Plane;
    public int WorkOffset { get; set; } = ModalState.Default.WorkOffset;
    public int? Spindle { get; set; }
    public double SpindleSpeed { get; set; }
    public bool Mist { get; set; }
    public bool Flood { get; set; }
    public int? Tool { get; set; }
    public int? PendingTool { get; set; }

    /// <summary>
    /// Axes whose position in the program's coordinates is unknown: the last move of the axis was in machine
    /// coordinates (<c>G53</c>), or one the machine made by itself (<see cref="GCodeEstimator"/>: a tool change, the
    /// way to the parking position). An absolute move of the axis, or <c>G92</c>, makes it known again.
    /// </summary>
    public HashSet<char> UnknownAxes { get; } = [];

    /// <summary>The modal state as it is now, for a program that starts here.</summary>
    public ModalState Modal =>
        new(UnitScale, Absolute, Plane, WorkOffset, FeedMmPerMin, MotionCode, Spindle, SpindleSpeed, Mist, Flood, RapidMmPerMin);

    // Per-line results
    public double LineSeconds { get; set; }
    public bool ToolChanged { get; set; }
    public bool SuppressMotion { get; set; }
    public bool FeedMove { get; set; }

    /// <summary><c>G53</c> on this line: its move is in machine coordinates.</summary>
    public bool MachineCoordinates { get; set; }

    public double EffectiveFeed => FeedMmPerMin > 0 ? FeedMmPerMin : Settings.DefaultFeedMmPerMin;

    public void Move(IMotionMode motion, int code)
    {
        Motion = motion;
        MotionCode = code;
    }

    /// <summary>An <c>F</c> word, in mm/min: the rate of the motion mode in force, as the firmware takes it.</summary>
    public void SetRate(double mmPerMin)
    {
        if (Motion.IsFeed) FeedMmPerMin = mmPerMin;
        else RapidMmPerMin = mmPerMin;
    }

    /// <summary>
    /// Keeps a cutting move to <paramref name="target"/> that takes the tool down (<see cref="Descents"/>). From a
    /// height that is not known (the machine stands up at one of its own) a move that names its height always does.
    /// </summary>
    public void NoteDescent(Point4 target, bool namesHeight)
    {
        var startKnown = !UnknownAxes.Contains('Z');
        var down = startKnown ? target.Z < Position.Z : namesHeight;
        if (Motion.IsFeed && down) Descents = Descents.With(Descents, startKnown ? Position.Z : null, EffectiveFeed);
    }

    public Point4 TargetOf(GCodeLine line)
    {
        double Axis(char letter, double current) => line[letter] is { } v
            ? (Absolute ? v * Scale(letter) : current + v * Scale(letter))
            : current;
        return new Point4(Axis('X', Position.X), Axis('Y', Position.Y), Axis('Z', Position.Z), Axis('A', Position.A));
    }

    private double Scale(char letter) => letter == 'A' ? 1 : UnitScale; // rotary axis stays in degrees
}

/// <summary>
/// Estimates the duration of every line of a program from distances and feeds (no acceleration model).
/// When the file carries an estimate in its header (<c>;@MKR|TIME</c>), the result is scaled to match it.
/// </summary>
public static class GCodeEstimator
{
    private static readonly char[] AxisLetters = { 'X', 'Y', 'Z', 'A' };

    /// <summary>
    /// <c>G28</c> lifts to the clearance height, then goes to the parking position, both given in machine coordinates
    /// in the machine's configuration (firmware, ATCHandler): where that is in the program's coordinates is not known.
    /// </summary>
    private static readonly char[] LostByParking = ['X', 'Y', 'Z'];

    /// <summary>
    /// A tool change ends at the clearance height above where it began (firmware, ATCHandler: it returns to the saved
    /// X and Y only), with a tool of another length: the height is not the program's last one.
    /// </summary>
    private static readonly char[] LostByToolChange = ['Z'];

    // Non-motion and modal G codes. Codes not listed are ignored for timing.
    private static readonly IReadOnlyDictionary<int, Action<EstimatorState, GCodeLine>> GCodes =
        new Dictionary<int, Action<EstimatorState, GCodeLine>>
        {
            [0] = (s, _) => s.Move(MotionModes.Rapid, 0),
            [1] = (s, _) => s.Move(MotionModes.Linear, 1),
            [2] = (s, _) => s.Move(MotionModes.ArcClockwise, 2),
            [3] = (s, _) => s.Move(MotionModes.ArcCounterClockwise, 3),
            [4] = (s, l) => { s.LineSeconds += Dwell.Seconds(l); s.SuppressMotion = true; },
            [10] = (s, _) => s.SuppressMotion = true,
            [17] = (s, _) => s.Plane = 17,
            [18] = (s, _) => s.Plane = 18,
            [19] = (s, _) => s.Plane = 19,
            [20] = (s, _) => s.UnitScale = 25.4,
            [21] = (s, _) => s.UnitScale = 1,
            [28] = (s, _) => { s.UnknownAxes.UnionWith(LostByParking); s.SuppressMotion = true; },
            [53] = (s, _) => s.MachineCoordinates = true,
            [54] = (s, _) => s.WorkOffset = 54,
            [55] = (s, _) => s.WorkOffset = 55,
            [56] = (s, _) => s.WorkOffset = 56,
            [57] = (s, _) => s.WorkOffset = 57,
            [58] = (s, _) => s.WorkOffset = 58,
            [59] = (s, _) => s.WorkOffset = 59,
            [90] = (s, _) => s.Absolute = true,
            [91] = (s, _) => s.Absolute = false,
            [92] = (s, l) => { s.Position = s.TargetOf(l); s.UnknownAxes.ExceptWith(AxisLetters.Where(l.Has)); s.SuppressMotion = true; },
        };

    private static readonly IReadOnlyDictionary<int, Action<EstimatorState, GCodeLine>> MCodes =
        new Dictionary<int, Action<EstimatorState, GCodeLine>>
        {
            [3] = (s, _) => s.Spindle = 3,
            [4] = (s, _) => s.Spindle = 4,
            [5] = (s, _) => s.Spindle = null,
            [6] = (s, _) =>
            {
                s.Tool = s.PendingTool;
                s.LineSeconds += s.Settings.ToolChangeSeconds;
                s.ToolChanged = true;
                s.UnknownAxes.UnionWith(LostByToolChange);
                s.Descents = null; // another tool goes down at feeds of its own
            },
            [7] = (s, _) => s.Mist = true,
            [8] = (s, _) => s.Flood = true,
            [9] = (s, _) => s.Mist = s.Flood = false,
        };

    public static GCodeAnalysis Analyze(string text, EstimatorSettings? settings = null) =>
        Analyze(text.Split('\n'), settings);

    /// <param name="rawLines">The file's lines without <c>\n</c> (a trailing <c>\r</c> is allowed).</param>
    public static GCodeAnalysis Analyze(IReadOnlyList<string> rawLines, EstimatorSettings? settings = null)
    {
        var machineLines = new MachineLineMap(rawLines);
        var lines = rawLines.Select(l => l.TrimEnd('\r')).ToList();
        var metadata = new HeaderMetadata();
        foreach (var line in lines) metadata.TryAdd(line);

        var state = new EstimatorState(Effective(metadata, settings));
        var steps = lines.Select(text => Step(state, GCodeLine.Parse(text))).ToList();
        return GCodeAnalysis.Build(lines, steps, metadata, machineLines);
    }

    /// <summary>
    /// Where a program is just before <paramref name="line"/> (1-based): its modal state, the tool's position (work
    /// coordinates, mm) and the tool in the spindle, by walking the lines before it.
    /// </summary>
    internal static ProgramPoint StateBefore(IReadOnlyList<string> lines, int line, HeaderMetadata metadata, EstimatorSettings? settings = null)
    {
        var state = new EstimatorState(Effective(metadata, settings));
        foreach (var text in lines.Take(Math.Clamp(line - 1, 0, lines.Count))) Step(state, GCodeLine.Parse(text));
        return new ProgramPoint(state.Modal, state.Position, state.Tool, state.UnknownAxes.ToHashSet(), state.Descents);
    }

    /// <summary>Every line of a program with where the tool was before it and what it did (work coordinates, mm).</summary>
    internal static IEnumerable<WalkedLine> Walk(IReadOnlyList<string> lines, HeaderMetadata metadata)
    {
        var state = new EstimatorState(Effective(metadata, null));
        for (var i = 0; i < lines.Count; i++)
        {
            var line = GCodeLine.Parse(lines[i]);
            var (start, unknownBefore) = (state.Position, state.UnknownAxes.ToHashSet());
            var step = Step(state, line);
            yield return new WalkedLine(i + 1, lines[i], line, start, unknownBefore, step, state.Modal, state.UnknownAxes.ToHashSet());
        }
    }

    private static EstimatorSettings Effective(HeaderMetadata metadata, EstimatorSettings? settings) =>
        (settings ?? EstimatorSettings.Default) with
        {
            RapidFeedMmPerMin = metadata.MaxFeedRate ?? (settings ?? EstimatorSettings.Default).RapidFeedMmPerMin,
        };

    private static LineStep Step(EstimatorState state, GCodeLine line)
    {
        state.LineSeconds = 0;
        state.ToolChanged = false;
        state.SuppressMotion = false;
        state.FeedMove = false;
        state.MachineCoordinates = false;

        var modalBefore = line.Codes('M').Contains(6) ? state.Modal : null; // where a program restarted at this tool change begins
        if (line['T'] is { } tool) state.PendingTool = (int)Math.Round(tool);
        if (line['S'] is { } speed && !line.Codes('G').Contains(4)) state.SpindleSpeed = speed; // G4 S is a dwell

        // A line that begins with its feed is a cutting move, whatever mode was in force (firmware, GcodeDispatch).
        if (line.Words is [('F', _), ..]) state.Move(MotionModes.Linear, 1);
        foreach (var code in line.Codes('G'))
            GCodes.GetValueOrDefault(code)?.Invoke(state, line);
        // After the G codes: an F is in the units its line sets (G20/G21) and for the motion mode its line sets.
        if (line['F'] is { } feed) state.SetRate(feed * state.UnitScale);
        foreach (var code in line.Codes('M'))
            MCodes.GetValueOrDefault(code)?.Invoke(state, line);

        IReadOnlyList<Point4> path = [];
        ArcGeometry? arc = null;
        var axes = AxisLetters.Where(line.Has).ToList();
        var positionLost = false;
        if (state.MachineCoordinates && axes.Count > 0)
        {
            // Where a move in machine coordinates ends in the program's coordinates is not known here (the work
            // offset is the machine's): those axes keep their last known value, marked unknown; no time, nothing drawn.
            state.UnknownAxes.UnionWith(axes);
            positionLost = true;
        }
        else if (!state.SuppressMotion && axes.Count > 0)
        {
            var target = state.TargetOf(line);
            state.NoteDescent(target, namesHeight: state.Absolute && axes.Contains('Z'));
            state.LineSeconds += state.Motion.Seconds(state, line, target);
            path = state.Motion.Path(state, line, target);
            arc = state.Motion.Arc(state, line, target);
            state.Position = target;
            state.FeedMove = state.Motion.IsFeed;
            if (state.Absolute) state.UnknownAxes.ExceptWith(axes);
        }

        return new LineStep(state.LineSeconds, state.Tool, state.ToolChanged, state.FeedMove, state.Position, path, modalBefore, positionLost, arc);
    }
}

/// <summary>A program's state between two lines: modal state, tool position (work coordinates, mm), tool in the spindle.</summary>
/// <param name="UnknownAxes">
/// Axes of <paramref name="Position"/> that are not known: the program last moved them in machine coordinates
/// (<c>G53</c>) or the machine moved them by itself (a tool change, <c>G28</c>), so their value there is an older one.
/// </param>
/// <param name="Descents">How the tool in the spindle has gone down at feed before the line; null when it has not.</param>
public sealed record ProgramPoint(ModalState Modal, Point4 Position, int? Tool, IReadOnlySet<char> UnknownAxes, Descents? Descents = null);

/// <summary>
/// How a program has taken its tool down at feed (<c>G1</c> to <c>G3</c> with a lower Z) since the last tool change:
/// what a copy that has to bring the tool back into a cut goes by (<see cref="ProgramResume"/>).
/// </summary>
/// <param name="HighestStartZ">
/// The highest point such a move began at (work coordinates, mm): from there down the program has never moved faster
/// than at feed. Infinite when one began at a height that is not known (<see cref="ProgramPoint.UnknownAxes"/>).
/// </param>
/// <param name="SlowestMmPerMin">The lowest feed of these moves: how carefully the program enters the work with this tool.</param>
public sealed record Descents(double HighestStartZ, double SlowestMmPerMin)
{
    /// <summary><paramref name="before"/> with one more move down.</summary>
    /// <param name="startZ">Where the move began; null when that height is not known.</param>
    internal static Descents With(Descents? before, double? startZ, double feedMmPerMin)
    {
        var start = startZ ?? double.PositiveInfinity;
        return before is null
            ? new Descents(start, feedMmPerMin)
            : new Descents(Math.Max(before.HighestStartZ, start), Math.Min(before.SlowestMmPerMin, feedMmPerMin));
    }
}

/// <summary>A line of a program as <see cref="GCodeEstimator.Walk"/> went through it.</summary>
/// <param name="Number">1-based.</param>
/// <param name="Start">The tool's position before the line (work coordinates, mm).</param>
/// <param name="UnknownBefore">Axes whose position was not known before the line (<see cref="ProgramPoint.UnknownAxes"/>).</param>
/// <param name="Modal">The modal state after the line.</param>
/// <param name="UnknownAfter">Axes whose position is not known after the line.</param>
internal sealed record WalkedLine(
    int Number, string Text, GCodeLine Line, Point4 Start, IReadOnlySet<char> UnknownBefore, LineStep Step, ModalState Modal,
    IReadOnlySet<char> UnknownAfter);

/// <param name="Path">Points the line's move passes through after its start (empty without a move).</param>
/// <param name="ModalBefore">The modal state before the line, kept for lines with a tool change (null elsewhere).</param>
/// <param name="PositionLost">The line moved in machine coordinates (<c>G53</c>): where the tool is afterwards is unknown.</param>
/// <param name="Arc">The arc the line's move follows (G2/G3); null for a straight move or none.</param>
internal sealed record LineStep(
    double Seconds, int? Tool, bool ToolChanged, bool FeedMove, Point4 EndPosition, IReadOnlyList<Point4> Path, ModalState? ModalBefore,
    bool PositionLost = false, ArcGeometry? Arc = null);
