using System.Globalization;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Job;

/// <summary>One start option in words: what it is called, how it is set, and whether it does anything.</summary>
public sealed record StartOptionLine(Text Label, Text Value, bool On);

/// <summary>Start options in words, for setups; each part is a text, shown with <c>T[part]</c>.</summary>
public static class StartOptionsText
{
    private static readonly IReadOnlyDictionary<string, JobMode> Modes =
        JobModes.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

    /// <summary>The options that are switched on, in a few words (for a list of setups).</summary>
    public static IEnumerable<Text> Summary(JobStartOptions options)
    {
        if (options.WorkOrigin != WorkOriginChoice.Keep) yield return Texts.Of("Job.Summary.Origin", WorkOriginLooks.For(options.WorkOrigin).Label);
        if (options.ScanMargin) yield return Texts.Of("Job.Summary.ScanMargin");
        if (options.ZProbe) yield return Texts.Of("Job.Summary.ZProbe");
        if (options.Leveling) yield return Texts.Of("Job.Summary.Leveling", options.LevelingPointsX, options.LevelingPointsY);
        foreach (var mode in ModesOn(options)) yield return mode;
        if (options.Timelapse) yield return Texts.Of("Job.Summary.Timelapse");
    }

    /// <summary>Every option with its values, one line each, as the Job card orders them.</summary>
    public static IEnumerable<StartOptionLine> Lines(JobStartOptions options)
    {
        yield return new(Texts.Of("Job.Options.WorkOrigin"), WorkOriginLooks.Describe(options), options.WorkOrigin != WorkOriginChoice.Keep);
        yield return Switched(Texts.Of("Job.Options.ZProbe"), options.ZProbe, options.ZProbeFromWorkOrigin
            ? Texts.Of("Setups.Options.ZProbe.FromOrigin", Exact(options.ZProbeOffsetX), Exact(options.ZProbeOffsetY))
            : Texts.Of("Setups.Options.ZProbe.FromCorner", Exact(options.ZProbeOffsetX), Exact(options.ZProbeOffsetY)));
        yield return Switched(Texts.Of("Job.Options.Leveling"), options.Leveling,
            Texts.Of("Setups.Options.Leveling.Grid", options.LevelingPointsX, options.LevelingPointsY, Exact(options.LevelingHeight)));
        yield return Switched(Texts.Of("Job.Options.ScanMargin"), options.ScanMargin, Texts.Of("Setups.Options.On"));
        yield return Switched(Texts.Of("Job.Options.Timelapse"), options.Timelapse, Texts.Of("Setups.Options.On"));
        foreach (var mode in ModesOn(options)) yield return new(mode, Texts.Of("Setups.Options.On"), On: true);
    }

    /// <summary>A length rounded for a glance.</summary>
    public static string Mm(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>A length as it was set.</summary>
    public static string Exact(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static StartOptionLine Switched(Text label, bool on, Text whenOn) =>
        new(label, on ? whenOn : Texts.Of("Setups.Options.Off"), on);

    /// <summary>The machine's job options that are on, by their names (a key no machine type knows shows as it is).</summary>
    private static IEnumerable<Text> ModesOn(JobStartOptions options) =>
        options.Modes.Where(m => m.Value).Select(m => Modes.TryGetValue(m.Key, out var mode) ? mode.Name : Text.Plain(m.Key));
}
