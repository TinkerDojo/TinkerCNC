namespace TinkerCNC.Jobs;

/// <summary>
/// The height map of auto leveling on the machine (firmware, CartGridStrategy). Probing the grid (<c>A B I J H</c> of
/// <c>M495</c>) measures the map and switches it on; from then on the machine corrects the height of every move over
/// the area that was probed (kept in machine coordinates), also in later programs, until another grid is probed, the
/// machine is reset, or <see cref="Clear"/>. While a map is on, the status report carries the field <c>O</c> (the
/// largest deviation measured).
/// </summary>
public static class HeightMap
{
    /// <summary><c>M370</c>: forgets the map; moves are no longer corrected (it answers <c>grid cleared and disabled</c>).</summary>
    public const string Clear = "M370";

    /// <summary>
    /// Whether a start makes the map of an earlier job wrong: it measures the stock anew (a new Z zero, or a new grid),
    /// so what was measured on the piece before no longer applies. Left on, that map would shift the Z zero probed
    /// now and bend the cuts of a job that does not level. A start that probes nothing (the same piece again, a
    /// restart at a tool operation, a resume) keeps the map it was leveled with.
    /// </summary>
    public static bool OutdatedBy(JobStartOptions options) => options.ProbesWorkZ || options.Leveling;
}
