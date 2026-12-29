using System.Globalization;
using TinkerCNC.Motion;

namespace TinkerCNC.MCP;

/// <summary>What the user reads before an AI may move the head or clear an alarm: what will happen, in numbers and in words.</summary>
internal static class ControlWording
{
    private const int Rotary = 3;
    private static readonly string[] Axes = ["X", "Y", "Z", "A"];

    /// <summary>What a distance along an axis means to somebody who stands in front of the machine.</summary>
    private sealed record Way(int Axis, bool Positive, Func<string, Text> Say);

    private static readonly IReadOnlyList<Way> Ways =
    [
        new(0, true, by => McpTexts.Of("Ask.JogRight", by)),
        new(0, false, by => McpTexts.Of("Ask.JogLeft", by)),
        new(1, true, by => McpTexts.Of("Ask.JogBack", by)),
        new(1, false, by => McpTexts.Of("Ask.JogFront", by)),
        new(2, true, by => McpTexts.Of("Ask.JogUp", by)),
        new(2, false, by => McpTexts.Of("Ask.JogDown", by)),
        new(Rotary, true, by => McpTexts.Of("Ask.JogTurn", by)),
        new(Rotary, false, by => McpTexts.Of("Ask.JogTurnBack", by)),
    ];

    private static readonly IReadOnlyDictionary<CoordinateFrame, Text> FrameNames = new Dictionary<CoordinateFrame, Text>
    {
        [CoordinateFrame.Work] = CoreTexts.Of("GoTo.WorkCoordinates"),
        [CoordinateFrame.Machine] = CoreTexts.Of("GoTo.MachineCoordinates"),
    };

    /// <summary>"The machine reports: Hold."</summary>
    public static Text StateNow(MachineSession session) => McpTexts.Of("Ask.StateNow", MachineSession.NotFreeState(session.LiveStatus));

    public static IReadOnlyList<Text> Unlock(MachineSession session) =>
    [
        MachineSession.IsAlarm(session.LiveStatus) ? McpTexts.Of("Ask.UnlockAlarm", session.AlarmText) : StateNow(session),
        McpTexts.Of("Ask.Unlock"),
    ];

    /// <summary>"X +10 mm, Z -1 mm".</summary>
    public static string Distances(double[] by) => string.Join(", ", Moved(by).Select(axis =>
        $"{Axes[axis]} {by[axis].ToString("+0.###;-0.###", CultureInfo.InvariantCulture)}{(axis == Rotary ? "°" : " mm")}"));

    /// <summary>"X 10, Y 20": the axes a position names.</summary>
    public static string Position(GoToRequest request) => string.Join(", ", new[] { (Axes[0], request.X), (Axes[1], request.Y), (Axes[2], request.Z) }
        .Where(axis => axis.Item2 is not null).Select(axis => $"{axis.Item1} {Number(axis.Item2!.Value)}"));

    public static IReadOnlyList<Text> Jog(MachineSession session, double[] by) =>
    [
        .. Moved(by).Select(axis => Ways.First(way => way.Axis == axis && way.Positive == by[axis] > 0).Say(Number(Math.Abs(by[axis])))),
        .. Now(session.LiveStatus, session.LiveStatus?.WorkPosition is { Length: >= 3 } ? CoordinateFrame.Work : CoordinateFrame.Machine, withRotary: Moved(by).Contains(Rotary)),
        .. Outside(session, by),
    ];

    public static IReadOnlyList<Text> Move(MachineSession session, GoToRequest request) =>
    [
        McpTexts.Of("Ask.MoveTo", Position(request), FrameNames[request.Frame]),
        Path(request),
        .. Now(session.LiveStatus, request.Frame, withRotary: false),
    ];

    // How the head gets there, as GoToPlanner sends it.
    private static Text Path(GoToRequest request) =>
        !request.LiftFirst || request is { X: null, Y: null } ? McpTexts.Of("Ask.MoveStraight")
        : request.Z is null ? McpTexts.Of("Ask.MoveLiftedStays")
        : McpTexts.Of("Ask.MoveLifted");

    private static IEnumerable<Text> Now(StatusReport? status, CoordinateFrame frame, bool withRotary)
    {
        if ((frame == CoordinateFrame.Work ? status?.WorkPosition : status?.MachinePosition) is not { Length: >= 3 } at) yield break;
        var shown = Enumerable.Range(0, withRotary && at.Length > Rotary ? 4 : 3).Select(axis => $"{Axes[axis]} {Number(at[axis])}");
        yield return McpTexts.Of("Ask.HeadNow", string.Join(", ", shown), FrameNames[frame]);
    }

    // A jog is not held to the travel by the app, so the user is told when it would leave it.
    private static IEnumerable<Text> Outside(MachineSession session, double[] by)
    {
        if (session.Limits.Travel is not { } travel || session.LiveStatus?.MachinePosition is not { Length: >= 3 } at) yield break;
        foreach (var axis in Moved(by).Where(axis => axis != Rotary))
        {
            var range = travel[(Axis)axis];
            if (!range.Contains(at[axis] + by[axis])) yield return McpTexts.Of("Ask.JogOutside", Axes[axis], Number(range.Min), Number(range.Max));
        }
    }

    private static IEnumerable<int> Moved(double[] by) => Enumerable.Range(0, by.Length).Where(axis => Math.Round(by[axis], 3) != 0);

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
