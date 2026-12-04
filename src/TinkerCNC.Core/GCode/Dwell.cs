using System.Globalization;

namespace TinkerCNC.GCode;

/// <summary>
/// <c>G4</c>, a wait in a program. The machine reads <c>P</c> as seconds, with decimals (firmware, Robot: it runs in
/// grbl mode, where P is decimal seconds as in LinuxCNC; only outside that mode is P milliseconds), and <c>S</c> as
/// whole seconds added to it. The moves queued before it finish first; the spindle keeps turning while it waits.
/// </summary>
public static class Dwell
{
    /// <summary>The wait a <c>G4</c> line asks for.</summary>
    public static double Seconds(GCodeLine line) => (line['P'] ?? 0) + (line['S'] ?? 0);

    /// <summary>A line that waits that long.</summary>
    public static string Command(double seconds) => "G4 P" + seconds.ToString("0.###", CultureInfo.InvariantCulture);
}
