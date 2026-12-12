namespace TinkerCNC;

/// <summary>
/// Measuring the tool in the spindle at the tool sensor (<c>M491</c>; firmware, ATCHandler): the machine lifts to the
/// clearance height, probes the sensor, sets the tool's length offset to the new reading less the reference reading
/// it keeps (taken when the probe was measured), and goes back to the clearance height and to where it was, with its
/// modes as before. The reference survives a power cut, so a tool measured again after one also makes up for Z
/// homing a little differently. The probe (0, 9999) is measured as the new reference instead, which moves every Z
/// zero, so only cutting tools are measured this way (<see cref="ManualToolChange.IsCuttingTool"/>).
/// </summary>
public static class ToolCalibration
{
    public const string Command = "M491";

    /// <summary>Whether <see cref="Command"/> measures this tool as a cutting tool (and not as the reference).</summary>
    public static bool Measures(int tool) => ManualToolChange.IsCuttingTool(tool);
}
