using System.Text.Json.Serialization;
using TinkerCNC.Jobs;

namespace TinkerCNC.MCP;

/// <summary>
/// The start options a caller wants changed, as a tool takes them: what is left out stays as it is. The names are
/// those of <see cref="JobStartOptions"/>, which a reading tool answers as it is; so what was read can be given back.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record JobOptionChanges
{
    [Description("Where the program's zero (X/Y) is put before it starts: keep (leave it as it is), bed_corner (the bed's reference corner plus the offset), head_position (where the head is now, plus the offset), xyz_probe (probe the stock's corner with the probe block).")]
    public WorkOriginChoice? WorkOrigin { get; init; }

    [Description("The offset in X from the bed corner or the head position, in millimetres.")]
    public double? OriginOffsetX { get; init; }

    [Description("The offset in Y from the bed corner or the head position, in millimetres.")]
    public double? OriginOffsetY { get; init; }

    [Description("The height of the XYZ probe block over the stock, in millimetres.")]
    public double? XyzProbeHeight { get; init; }

    [Description("The diameter of the tool that touches the XYZ probe block, in millimetres.")]
    public double? XyzProbeToolDiameter { get; init; }

    [Description("Trace the program's outline at the clearance height before starting, to check that it fits the stock.")]
    public bool? ScanMargin { get; init; }

    [Description("Measure the stock's top with the probe and make it Z zero.")]
    public bool? ZProbe { get; init; }

    [Description("Whether the Z probe's offset counts from the work origin (true) or from the front left corner of the program's cutting moves (false).")]
    public bool? ZProbeFromWorkOrigin { get; init; }

    [Description("Where the Z probe touches, in X, in millimetres from what z_probe_from_work_origin names.")]
    public double? ZProbeOffsetX { get; init; }

    [Description("Where the Z probe touches, in Y, in millimetres from what z_probe_from_work_origin names.")]
    public double? ZProbeOffsetY { get; init; }

    [Description("Probe a grid over the program's area and follow the measured surface.")]
    public bool? Leveling { get; init; }

    [Description("Points of the leveling grid in X, 2 to 15.")]
    public int? LevelingPointsX { get; init; }

    [Description("Points of the leveling grid in Y, 2 to 15.")]
    public int? LevelingPointsY { get; init; }

    [Description("The height above the surface at which the probe moves between the grid's points, in millimetres.")]
    public double? LevelingHeight { get; init; }

    [Description("The machine's own job options by their key (get_job lists the ones this machine has), each true or false. Keys that are left out stay as they are.")]
    public Dictionary<string, bool>? Modes { get; init; }

    [Description("Record a time-lapse of the job with the machine's camera, on this computer.")]
    public bool? Timelapse { get; init; }

    /// <summary>Whether nothing at all is to be changed.</summary>
    [JsonIgnore]
    public bool IsEmpty => this == new JobOptionChanges();

    /// <summary>
    /// Writes what is named into <paramref name="options"/>. Where a program is loaded, the two that depend on it
    /// (<see cref="ZProbe"/> and <see cref="ZProbeFromWorkOrigin"/>) are set through the job's own service first, which
    /// keeps the probing point in place; here they are plain values.
    /// </summary>
    public void ApplyTo(JobStartOptions options)
    {
        options.WorkOrigin = WorkOrigin ?? options.WorkOrigin;
        options.OriginOffsetX = OriginOffsetX ?? options.OriginOffsetX;
        options.OriginOffsetY = OriginOffsetY ?? options.OriginOffsetY;
        options.XyzProbeHeight = XyzProbeHeight ?? options.XyzProbeHeight;
        options.XyzProbeToolDiameter = XyzProbeToolDiameter ?? options.XyzProbeToolDiameter;
        options.ScanMargin = ScanMargin ?? options.ScanMargin;
        options.ZProbe = ZProbe ?? options.ZProbe;
        options.ZProbeFromWorkOrigin = ZProbeFromWorkOrigin ?? options.ZProbeFromWorkOrigin;
        options.ZProbeOffsetX = ZProbeOffsetX ?? options.ZProbeOffsetX;
        options.ZProbeOffsetY = ZProbeOffsetY ?? options.ZProbeOffsetY;
        options.Leveling = Leveling ?? options.Leveling;
        options.LevelingPointsX = LevelingPointsX ?? options.LevelingPointsX;
        options.LevelingPointsY = LevelingPointsY ?? options.LevelingPointsY;
        options.LevelingHeight = LevelingHeight ?? options.LevelingHeight;
        options.Timelapse = Timelapse ?? options.Timelapse;
        foreach (var (key, on) in Modes ?? []) options.Modes[key] = on;
    }
}
