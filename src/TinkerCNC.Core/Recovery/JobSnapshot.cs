namespace TinkerCNC.Recovery;

/// <summary>
/// Where a machine's job was when it was last seen running: enough to resume it at that line after an emergency stop,
/// an alarm or a machine switched off (<see cref="GCode.ProgramResume"/>), also after the app was closed.
/// </summary>
/// <param name="Machine">The machine's address.</param>
/// <param name="Md5">The program's content in the program cache (the copy of the program that ran).</param>
/// <param name="Line">The line it was running (1-based, the file's own numbering).</param>
/// <param name="LineCount">The program's length, for "line n of m".</param>
/// <param name="WorkZero">Work zero then, in machine coordinates as the tool's tip sees them; null when unknown.</param>
/// <param name="Leveled">Ran with a height map on the machine (started with auto leveling, or on the map of one).</param>
/// <param name="RecordedUtc">When the line was seen.</param>
/// <param name="HeightMap">
/// That height map as the machine reported it, which a resume works into the program, since the machine forgets it
/// when switched off (<see cref="GCode.HeightMapCompensation"/>); null when it could not be read.
/// </param>
/// <param name="Tool">
/// The tool in the spindle then and its length offset, which every height of the job depends on; null when the machine
/// reported none (or the snapshot is older than this field).
/// </param>
public sealed record JobSnapshot(
    string Machine, string FileName, string Md5, int Line, int LineCount, double[]? WorkZero, bool Leveled, DateTime RecordedUtc,
    Jobs.MeasuredHeightMap? HeightMap = null, ToolLength? Tool = null)
{
    public double Fraction => LineCount > 0 ? (double)Line / LineCount : 0;
}
