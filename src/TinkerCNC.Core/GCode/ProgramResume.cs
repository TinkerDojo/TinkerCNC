using System.Globalization;
using System.Text;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;

namespace TinkerCNC.GCode;

/// <summary>What a resume needs to know about the machine.</summary>
/// <param name="ClearanceZ">Safe height in machine coordinates (<c>coordinate.clearance_z</c>), lifted to first.</param>
/// <param name="WorkZero">
/// Work zero as it was when the job stopped (machine coordinates as the tool's tip sees them,
/// <see cref="StatusReport.WorkZero"/>). Its X and Y are set again (<c>G10 L2 P0 X Y</c>); its Z is only compared with
/// <paramref name="MachineWorkZero"/> (<see cref="ProgramResume.WorkZeroToleranceMm"/>). Null: the work origin is kept
/// as it is.
/// </param>
/// <param name="SpinUpSeconds">Wait after switching the spindle on, before the tool goes down.</param>
/// <param name="HeightMap">
/// The height map the job was leveled with, worked into the rest of the program (<see cref="HeightMapCompensation"/>);
/// only with <paramref name="WorkZero"/>, which places it under the program. Null: the program runs as it is.
/// </param>
/// <param name="MachineWorkZero">Work zero as the machine reports it now; null when it reports none.</param>
/// <param name="ToolThen">The tool in the spindle when the job stopped, with its length offset; null when not known.</param>
/// <param name="ToolNow">The tool in the spindle now, with its length offset; null when the machine reports none.</param>
/// <param name="MeasureTool">
/// Measure the line's tool again before going down (<see cref="ToolCalibration"/>), instead of trusting the length the
/// machine kept: only a cutting tool the program names before the line can be measured so.
/// </param>
public sealed record ResumeContext(
    double ClearanceZ, double[]? WorkZero, double SpinUpSeconds = 4, MeasuredHeightMap? HeightMap = null, double[]? MachineWorkZero = null,
    ToolLength? ToolThen = null, ToolLength? ToolNow = null, bool MeasureTool = false)
{
    /// <summary>Whether the approach measures the tool again (<see cref="MeasureTool"/>, and a cutting tool at the line).</summary>
    /// <param name="toolAtLine">The tool the program has selected before the line; null for none.</param>
    internal bool MeasuresTool(int? toolAtLine) => MeasureTool && toolAtLine is { } tool && ToolCalibration.Measures(tool);

    /// <summary>The height map with where it lies under the program, when the resume follows one.</summary>
    internal (MeasuredHeightMap Map, double[] WorkZero)? Leveling => HeightMap is { } map && WorkZero is { } zero ? (map, zero) : null;

    /// <summary>The machine's Z zero and the stopped job's, when they are both known and not the same.</summary>
    internal (double Now, double Then)? ChangedHeight =>
        WorkZero is [_, _, var then, ..] && MachineWorkZero is [_, _, var now, ..] && Math.Abs(now - then) > ProgramResume.WorkZeroToleranceMm
            ? (now, then)
            : null;

    /// <summary>
    /// The length offset of the tool that cuts on and the one the job stopped with, when they are not the same while the
    /// same tool is still in the spindle: the machine measures nothing on the way (<c>M6</c> to the tool it has does
    /// nothing), so every height would be off by the difference. A resume that changes to the line's tool, or measures
    /// it again (<see cref="MeasuresTool"/>), measures it anew, which is not compared.
    /// </summary>
    /// <param name="toolAtLine">The tool the program has selected before the line (<c>M6 T</c> of the approach); null for none.</param>
    internal (double Now, double Then)? ChangedToolLength(int? toolAtLine) =>
        !MeasuresTool(toolAtLine) && ToolThen is { } then && ToolNow is { } now && now.Tool == then.Tool && (toolAtLine is null || toolAtLine == now.Tool)
        && Math.Abs(now.OffsetMm - then.OffsetMm) > ProgramResume.ToolLengthToleranceMm
            ? (now.OffsetMm, then.OffsetMm)
            : null;
}

/// <summary>
/// Resumes a program at any line after it stopped (an emergency stop, an alarm, a machine switched off), as a copy
/// that begins there. The firmware plays a file from its first line only, so the copy first brings the machine back
/// into the program's state at that line, then carries on with it:
/// <list type="number">
/// <item>the plane and work offset, and the work origin's X and Y as they were (<see cref="ResumeContext.WorkZero"/>);</item>
/// <item>the tool of that line (<c>M6 T</c>): the machine changes to it and measures it when another tool is in the
/// spindle, and does nothing when it is the tool it has (firmware, ATCHandler); measured again on request
/// (<see cref="ResumeContext.MeasureTool"/>, <c>M491</c>);</item>
/// <item>up to the clearance height (<c>G53 G0 Z</c>), across to where the tool was before that line, spindle and
/// air as they were, a pause for the spindle to reach speed, then down to that point at feed. The tool was there, so
/// the way down is cut free, but only as exactly as the machine finds the place again (homed anew, the tool measured
/// anew, chips in the cut): where the program itself went down slower than it cuts, the copy does too, from the
/// height the program went down from (<see cref="Descents"/>). It stays up when the height there is not known: the
/// program had lifted in machine coordinates, <c>G53</c>, or changed the tool;</item>
/// <item>units, absolute or incremental moves, the motion mode and feed of that line, then the line and the rest; a
/// line inside a run of arcs gets its <c>G2</c>/<c>G3</c> written out (<see cref="ModalMotion"/>).</item>
/// </list>
/// The approach is written in millimetres and absolute coordinates whatever the program uses.
/// <para>
/// The Z zero is not set again. The machine keeps the work origin (<c>G54</c>), the tool in the spindle and its
/// measured length when switched off, and <c>G10 L2</c> with a <c>Z</c> word does more than set the offset: it makes
/// the tool in the spindle the reference tool and forgets its measured length (firmware, Robot: G10 and
/// clearToolOffset), so every height after it would be off by that length. A machine whose Z zero is no longer the
/// job's (<see cref="ResumeContext.MachineWorkZero"/>) is therefore not resumed at all, nor one whose tool, still in
/// the spindle, has another length offset now than when the job stopped (<see cref="ResumeContext.ToolNow"/>): that
/// work zero leaves the length out, but every height depends on it.
/// </para>
/// <para>
/// A job that was leveled goes on following its height map (<see cref="ResumeContext.HeightMap"/>): the machine's own
/// map is switched off first (<c>M370</c>; one still on would correct twice), the way down ends at the height the map
/// gives there, and the rest of the program is written with the map worked in.
/// </para>
/// </summary>
public static class ProgramResume
{
    /// <summary>Feed for the way down when the program has set none yet.</summary>
    public const double DefaultPlungeMmPerMin = 300;

    /// <summary>
    /// How far the machine's Z zero may be off the stopped job's and still count as the same (mm): the status report
    /// gives positions to 0.0001 mm and the tool's length to 0.001 mm.
    /// </summary>
    public const double WorkZeroToleranceMm = 0.01;

    /// <summary>
    /// How far the tool's length offset may be off the stopped job's and still count as the same (mm): the machine
    /// keeps the offset it measured and reports it to 0.001 mm, so the same tool reads the same; a new measurement
    /// differs by more.
    /// </summary>
    public const double ToolLengthToleranceMm = 0.002;

    /// <exception cref="LocalizedException">
    /// The machine's Z zero is not the stopped job's, where the tool was before the line is not known, or the height
    /// map can't be worked into the rest of the program (<see cref="HeightMapCompensation"/>).
    /// </exception>
    public static RestartProgram From(GCodeAnalysis analysis, string fileName, int line, ResumeContext context)
    {
        var at = Math.Clamp(line, 1, analysis.LineCount);
        var point = analysis.StateBefore(at);
        var modal = point.Modal;
        if (context.ChangedHeight is var (now, then))
            throw new LocalizedException(CoreTexts.Of("Resume.HeightChanged", N(now), N(then), modal.WorkOffset));
        if (context.ChangedToolLength(point.Tool) is var (lengthNow, lengthThen))
            throw new LocalizedException(CoreTexts.Of("Resume.ToolLengthChanged", context.ToolNow!.Tool, N(lengthNow), N(lengthThen), N(lengthNow - lengthThen)));
        var preamble = new List<string> { $"; TinkerCNC: {fileName} resumed at line {at} of {analysis.LineCount}" };
        if (context.Leveling is not null) preamble.Add(HeightMap.Clear);
        preamble.AddRange(Approach(point, context, at));
        preamble.Add(modal.UnitScale == 1 ? "G21" : "G20");
        preamble.Add(modal.Absolute ? "G90" : "G91");
        preamble.AddRange(modal.FeedLines());
        var rest = context.Leveling is (var map, var zero) ? HeightMapCompensation.Apply(analysis, at, map, zero) : ModalMotion.WrittenOut(analysis, at, modal);
        var text = string.Join('\n', preamble.Concat(rest)) + "\n";
        var measuredAt = preamble.IndexOf(ToolCalibration.Command);
        return new RestartProgram(NameFor(fileName, at), Encoding.UTF8.GetBytes(text),
            CoreTexts.Of("Resume.Description", fileName, at, analysis.LineCount), preamble, measuredAt < 0 ? null : measuredAt + 2);
    }

    /// <summary><c>part_resume_L1234.nc</c>.</summary>
    public static string NameFor(string fileName, int line)
    {
        var dot = fileName.LastIndexOf('.');
        var (stem, extension) = dot <= 0 ? (fileName, "") : (fileName[..dot], fileName[dot..]);
        return $"{stem}_resume_L{line}{extension}";
    }

    /// <summary>
    /// From wherever the machine is to the tool's position before the line, in mm and absolute coordinates. When the
    /// tool's height there is not known (<see cref="ProgramPoint.UnknownAxes"/>: a <c>G53</c> retract, a tool change),
    /// the tool stays at the clearance height instead of going down; an unknown X or Y can't be approached at all.
    /// </summary>
    /// <exception cref="LocalizedException">The tool's X or Y before the line is not known.</exception>
    private static IEnumerable<string> Approach(ProgramPoint point, ResumeContext context, int line)
    {
        var (modal, at, unknown) = (point.Modal, point.Position, point.UnknownAxes);
        if (unknown.Contains('X') || unknown.Contains('Y')) throw new LocalizedException(CoreTexts.Of("Resume.PositionUnknown", line));
        yield return "G21";
        yield return "G90";
        yield return $"G{modal.Plane}";
        yield return $"G{modal.WorkOffset}";
        if (context.WorkZero is [var x, var y, ..]) yield return $"G10 L2 P0 X{N(x)} Y{N(y)}";
        if (point.Tool is { } tool)
        {
            yield return $"M6 T{tool}";
            if (context.MeasuresTool(tool)) yield return ToolCalibration.Command;
        }
        yield return $"G53 G0 Z{N(context.ClearanceZ)}";
        yield return at.A == 0 || unknown.Contains('A') ? $"G0 X{N(at.X)} Y{N(at.Y)}" : $"G0 X{N(at.X)} Y{N(at.Y)} A{N(at.A)}";
        if (modal.Spindle is { } spindle)
        {
            yield return $"M{spindle} S{N(modal.SpindleSpeed)}";
            yield return Dwell.Command(context.SpinUpSeconds);
        }
        if (modal.Mist) yield return "M7";
        if (modal.Flood) yield return "M8";
        if (unknown.Contains('Z')) yield break;
        var raised = context.Leveling is (var map, var zero) ? HeightMapCompensation.OffsetAt(map, at, zero) : 0;
        foreach (var (z, feed) in WayDown(point)) yield return $"G1 Z{N(z + raised)} F{N(feed)}";
    }

    /// <summary>
    /// Down to the tool's height before the line (work coordinates, mm) at the feed in force. A tool that is down
    /// where the program took it slower than that (<see cref="Descents"/>: its feed into the work) goes back as
    /// slowly, from the height the program went down from; above that height nothing was ever in its way.
    /// </summary>
    private static IEnumerable<(double Z, double FeedMmPerMin)> WayDown(ProgramPoint point)
    {
        var depth = point.Position.Z;
        var feed = point.Modal.FeedMmPerMin > 0 ? point.Modal.FeedMmPerMin : DefaultPlungeMmPerMin;
        if (point.Descents is not { } descents || descents.SlowestMmPerMin >= feed || depth >= descents.HighestStartZ)
        {
            yield return (depth, feed);
            yield break;
        }
        if (double.IsFinite(descents.HighestStartZ)) yield return (descents.HighestStartZ, feed);
        yield return (depth, descents.SlowestMmPerMin);
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
