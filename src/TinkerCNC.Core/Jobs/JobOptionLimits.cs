using TinkerCNC.Localization;

namespace TinkerCNC.Jobs;

/// <summary>What one number among the start options may be, and what is said when it is not.</summary>
public sealed record JobOptionLimit(Func<JobStartOptions, double> Value, double Min, double Max, Func<Text> Otherwise);

/// <summary>
/// The limits of the start options, for whoever hands over finished values: a tool, for a job or for a setup. The
/// dashboard's fields have the same ones, but take what is typed and say beside it what is wrong with it.
/// </summary>
public static class JobOptionLimits
{
    private static readonly IReadOnlyList<JobOptionLimit> All =
    [
        new(o => o.XyzProbeHeight, 0, double.MaxValue, () => CoreTexts.Of("Options.ProbeBlockHeight")),
        new(o => o.XyzProbeToolDiameter, 0, double.MaxValue, () => CoreTexts.Of("Options.ProbeToolDiameter")),
        new(o => o.LevelingPointsX, JobStartOptions.MinLevelingPoints, JobStartOptions.MaxLevelingPoints, LevelingPoints),
        new(o => o.LevelingPointsY, JobStartOptions.MinLevelingPoints, JobStartOptions.MaxLevelingPoints, LevelingPoints),
        new(o => o.LevelingHeight, JobStartOptions.MinLevelingHeight, JobStartOptions.MaxLevelingHeight,
            () => CoreTexts.Of("Start.LevelingHeight", JobStartOptions.MinLevelingHeight, JobStartOptions.MaxLevelingHeight)),
    ];

    private static readonly IReadOnlyList<Func<JobStartOptions, double>> Lengths =
    [
        o => o.OriginOffsetX, o => o.OriginOffsetY, o => o.XyzProbeHeight, o => o.XyzProbeToolDiameter, o => o.ZProbeOffsetX, o => o.ZProbeOffsetY,
        o => o.LevelingHeight,
    ];

    /// <summary>
    /// Refuses what is no way to set the work origin, no number at all or no job option the app knows, and, when asked
    /// to, numbers outside their limits.
    /// </summary>
    /// <param name="before">The options as they were: a number that did not change is not looked at.</param>
    /// <param name="numbers">Whether the limits of the numbers count.</param>
    /// <exception cref="LocalizedException">What is wrong.</exception>
    public static void Require(JobStartOptions options, JobStartOptions before, bool numbers)
    {
        if (!Enum.IsDefined(options.WorkOrigin)) throw new LocalizedException(CoreTexts.Of("Options.WorkOrigin"));
        if (Lengths.Any(length => !double.IsFinite(length(options)))) throw new LocalizedException(CoreTexts.Of("Options.NotANumber"));
        var known = JobModes.All.Select(m => m.Key).ToList();
        var unknown = options.Modes.Keys.Except(before.Modes.Keys).Except(known).ToList();
        if (unknown.Count > 0) throw new LocalizedException(CoreTexts.Of("Options.UnknownMode", string.Join(", ", unknown), string.Join(", ", known)));
        if (!numbers) return;
        if (All.FirstOrDefault(l => l.Value(options) != l.Value(before) && Outside(l, l.Value(options))) is { } limit)
            throw new LocalizedException(limit.Otherwise());
    }

    private static bool Outside(JobOptionLimit limit, double value) => value < limit.Min || value > limit.Max;

    private static Text LevelingPoints() => CoreTexts.Of("Start.LevelingPoints", JobStartOptions.MinLevelingPoints, JobStartOptions.MaxLevelingPoints);
}
