using System.Globalization;

namespace TinkerCNC.Simulator;

/// <param name="Speed">Job playback speed factor (time-lapse for demos).</param>
/// <param name="StartJob">Start the demo job at startup, as if it was started on the machine itself.</param>
/// <param name="QueryReportsMd5">Whether the 0xB7 running-file reply includes the MD5 (<c>--query-path-only</c> turns it off).</param>
/// <param name="LegacyLineCounter">Report the line last handed to the planner like firmware before 2026-08-04
/// (<c>--legacy-line-counter</c>), instead of the feed move being executed.</param>
/// <param name="ManualToolChange">Wait in state <c>Tool</c> at every M6 until <c>M490.2</c>, like a machine without
/// an automatic tool changer (<c>--manual-tool-change</c>).</param>
/// <param name="PauseLiftsZ">After <c>suspend</c>, lift the head 5 mm like a machine configured with an
/// <c>after_suspend_gcode</c> (<c>--pause-lifts-z</c>).</param>
/// <param name="MeasureDriftMm">How much longer <c>M491</c> in a program measures the tool than the length it had, like a
/// machine that homed a little differently after a power cut (<c>--measure-drift 0.1</c>).</param>
public sealed record SimulatorOptions(
    string Name, string Ip, int VideoPort, double Speed, bool StartJob, bool QueryReportsMd5, bool LegacyLineCounter,
    bool ManualToolChange, bool PauseLiftsZ, double MeasureDriftMm = 0)
{
    public static SimulatorOptions Parse(string[] args)
    {
        string? Arg(string key) => args.SkipWhile(a => a != key).Skip(1).FirstOrDefault();
        return new SimulatorOptions(
            Arg("--name") ?? "Simulator",
            Arg("--ip") ?? "127.0.0.1",
            int.Parse(Arg("--video-port") ?? "82"),
            double.Parse(Arg("--speed") ?? "10", System.Globalization.CultureInfo.InvariantCulture),
            args.Contains("--job"),
            !args.Contains("--query-path-only"),
            args.Contains("--legacy-line-counter"),
            args.Contains("--manual-tool-change"),
            args.Contains("--pause-lifts-z"),
            double.Parse(Arg("--measure-drift") ?? "0", System.Globalization.CultureInfo.InvariantCulture));
    }
}

/// <summary>What command handlers can act on.</summary>
public sealed record SimContext(SimMachine Machine, JobPlayer Job, SimFileSystem Files, SimulatorOptions Options);

public readonly record struct Position(double X, double Y, double Z, double A)
{
    public static Position operator +(Position a, Position b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.A + b.A);
    public static Position operator -(Position a, Position b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.A - b.A);
    public Position Lerp(Position to, double t) => new(X + (to.X - X) * t, Y + (to.Y - Y) * t, Z + (to.Z - Z) * t, A + (to.A - A) * t);

    public string Format()
    {
        static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);
        return $"{F(X)},{F(Y)},{F(Z)},{F(A)}";
    }
}

/// <summary>Simulated machine state shared by all connections.</summary>
public sealed class SimMachine
{
    private readonly object _gate = new();
    private int _clients;

    public string State { get; private set; } = "Idle";

    // States the firmware reports before a feed hold (Kernel::get_state: suspend, wait, tool, alarm, home, hold).
    private static readonly HashSet<string> AboveFeedHold = ["Pause", "Wait", "Tool", "Alarm", "Home"];
    private int _heldMoves;

    /// <summary>Feed hold (<c>!</c> until <c>~</c>): a new move waits before it starts; reported as <c>Hold</c>.</summary>
    public bool FeedHold { get; private set; }

    /// <summary>The state in status reports: <see cref="State"/>, or <c>Hold</c> during a feed hold.</summary>
    public string ReportedState
    {
        get
        {
            lock (_gate) return FeedHold && !AboveFeedHold.Contains(State) ? "Hold" : State;
        }
    }

    /// <summary>Whether a move waits for the feed hold to go; like the firmware, text commands wait behind it.</summary>
    public bool MoveHeld => Volatile.Read(ref _heldMoves) > 0;
    // Machine coordinates as on the real machine: homing goes to the far corner (0, 0, 0), everything else is negative.
    public Position MachinePosition { get; private set; } = new(-100, -120, -10, 0);
    public Position WorkOffset { get; private set; } = new(-185, -190, -60, 0);

    /// <summary>Travel in mm (machine coordinates run from −Travel to 0), as a compact machine reports it.</summary>
    public static readonly Position Travel = new(207, 206, 102, 0);

    /// <summary>
    /// Configuration answered to "config-get sd …", as read from a compact machine (only the settings the machine has).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Config = new Dictionary<string, string>
    {
        ["soft_endstop.x_min"] = "-207.0",
        ["soft_endstop.y_min"] = "-206.0",
        ["soft_endstop.z_min"] = "-102.0",
        ["coordinate.anchor1_x"] = "-190.3",
        ["coordinate.anchor1_y"] = "-194.114",
        ["coordinate.clearance_z"] = "-3.0",
    };
    public string? Alarm { get; private set; }

    /// <summary>The height map of auto leveling (<c>M495 … A B I J H</c>).</summary>
    public SimHeightMap HeightMap { get; } = new();
    public int ActiveTool { get; private set; } = 1;

    /// <summary>The tool's length offset (mm), reported in <c>T</c>; set by measuring it (<see cref="MeasureTool"/>).</summary>
    public double ToolLengthOffset { get; private set; }

    /// <summary>Compressed air (M7 / M9).</summary>
    public bool AirOn { get; set; }

    /// <summary>Tool a manual tool change waits for, or −1.</summary>
    public int TargetTool { get; private set; } = -1;

    public bool WaitingForTool => State == TinkerCNC.ManualToolChange.WaitingState;
    public bool Busy => _clients > 0;
    public bool InAlarm => Alarm is not null;

    /// <summary>
    /// Reported feed override. Playing faster than real time is what an override does, so the playback speed is
    /// reported here and remaining times and recorded operation times stay consistent.
    /// </summary>
    public double FeedOverridePercent { get; init; } = 100;

    public void ClientConnected() => Interlocked.Increment(ref _clients);
    public void ClientDisconnected() => Interlocked.Decrement(ref _clients);

    /// <summary>Status report; F is "current feed, programmed feed, override %".</summary>
    public string StatusReport(params string?[] extraFields)
    {
        lock (_gate)
        {
            var fields = new List<string?>
            {
                FeedHold && !AboveFeedHold.Contains(State) ? "Hold" : State, $"MPos:{MachinePosition.Format()}", $"WPos:{(MachinePosition - WorkOffset).Format()}",
                string.Create(CultureInfo.InvariantCulture, $"F:0,0,{FeedOverridePercent:0}"), "S:0,100",
                string.Create(CultureInfo.InvariantCulture, $"T:{ActiveTool},{ToolLengthOffset:0.000},{TargetTool}"), "L:0", "V:0", HeightMap.StatusField,
            };
            fields.AddRange(extraFields);
            return "<" + string.Join('|', fields.OfType<string>()) + ">";
        }
    }

    public void SetWorkPosition(Position work)
    {
        lock (_gate) MachinePosition = work + WorkOffset;
    }

    public void SetMachinePosition(Position machine)
    {
        lock (_gate) MachinePosition = machine;
    }

    public void SetState(string state)
    {
        lock (_gate) State = state;
    }

    public void SetFeedHold(bool on)
    {
        lock (_gate) FeedHold = on;
    }

    /// <summary>Returns once a waiting move went on (text commands are read after it).</summary>
    public async Task WhileMoveHeldAsync()
    {
        while (MoveHeld) await Task.Delay(50);
    }

    /// <summary>M6 without a tool changer: wait in state <c>Tool</c> (firmware M490.1).</summary>
    public void RequestTool(int tool)
    {
        lock (_gate) { TargetTool = tool; State = TinkerCNC.ManualToolChange.WaitingState; }
    }

    /// <summary><c>M490.2</c>: the new tool is in, carry on; false when nothing was waiting.</summary>
    public bool ConfirmTool()
    {
        lock (_gate)
        {
            if (!WaitingForTool) return false;
            ActiveTool = TargetTool;
            TargetTool = -1;
            State = "Run";
            return true;
        }
    }

    public void RaiseAlarm(string message)
    {
        lock (_gate) { Alarm = message; State = "Alarm"; }
    }

    public void ClearAlarm()
    {
        lock (_gate) { Alarm = null; State = "Idle"; }
    }

    /// <summary>Ctrl-X: the firmware halts and stays locked in an alarm until it is unlocked.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            Alarm ??= "ALARM: Abort during cycle";
            State = "Alarm";
            FeedHold = false;
        }
    }

    public void SetWorkOrigin()
    {
        lock (_gate) WorkOffset = MachinePosition;
    }

    /// <summary>G10 L2: the work offset's X/Y become these machine coordinates (an axis left out stays).</summary>
    public void SetWorkOffset(double? x, double? y)
    {
        lock (_gate) WorkOffset = WorkOffset with { X = x ?? WorkOffset.X, Y = y ?? WorkOffset.Y };
    }

    public void SetActiveTool(int tool)
    {
        lock (_gate) ActiveTool = tool;
    }

    /// <summary><c>M491</c>: the tool in the spindle measured again, <paramref name="driftMm"/> longer than it was.</summary>
    public void MeasureTool(double driftMm)
    {
        lock (_gate) ToolLengthOffset += driftMm;
    }

    /// <summary>
    /// Animates a move to <paramref name="target"/>, reporting <paramref name="state"/> meanwhile. While a program is
    /// paused the state stays <c>Pause</c>, as moves in between do not end the pause; a move of a running program
    /// leaves it in <c>Run</c>. Like the firmware, a move that goes nowhere is skipped, and a new move waits while the
    /// feed hold is on.
    /// </summary>
    public async Task MoveToAsync(Position target, string state)
    {
        if (Distance(MachinePosition, target) < 0.00001) return;
        Interlocked.Increment(ref _heldMoves);
        try
        {
            while (FeedHold) await Task.Delay(50);
        }
        finally
        {
            Interlocked.Decrement(ref _heldMoves);
        }
        Position start;
        string after;
        lock (_gate)
        {
            start = MachinePosition;
            after = State is JobSuspension.SuspendedState or "Run" ? State : "Idle";
            State = after == JobSuspension.SuspendedState ? after : state;
        }
        const int steps = 12;
        for (var i = 1; i <= steps; i++)
        {
            lock (_gate) MachinePosition = start.Lerp(target, i / (double)steps);
            await Task.Delay(40);
        }
        SetState(after);
    }

    public Task MoveByAsync(Position delta, string state) => MoveToAsync(MachinePosition + delta, state);

    private static double Distance(Position a, Position b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z) + (a.A - b.A) * (a.A - b.A));
}
