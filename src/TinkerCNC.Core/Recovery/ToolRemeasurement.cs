namespace TinkerCNC.Recovery;

/// <summary>
/// A resume measured its tool again (<see cref="ToolCalibration"/>): the length offset it measured against the one the
/// job stopped with. The difference is what keeping the stored offset would have put on every height: Z homing a
/// little differently after a power cut, the machine warming or cooling, a tool that slipped in the collet, a stored
/// offset that was wrong.
/// </summary>
/// <param name="Before">The tool and its offset when the job stopped; null when not known.</param>
/// <param name="After">The tool and its offset measured now.</param>
public sealed record ToolRemeasurement(ToolLength? Before, ToolLength After)
{
    /// <summary>
    /// A change larger than this (mm) is more than the sensor's repeatability and the machine warming can explain: the
    /// tool slipped, or the length stored before was wrong.
    /// </summary>
    public const double LargeChangeMm = 0.05;

    /// <summary>How much longer the tool measured now than when the job stopped (mm); null when that is not known or another tool is in.</summary>
    public double? Change => Before is { } before && before.Tool == After.Tool ? After.OffsetMm - before.OffsetMm : null;

    public bool IsLarge => Change is { } change && Math.Abs(change) > LargeChangeMm;
}
