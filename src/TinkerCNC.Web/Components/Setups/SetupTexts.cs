using TinkerCNC.Jobs;
using TinkerCNC.Web.Components.Job;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>Facts of a setup or of one of its files in words (<c>T</c>: the texts of the browser tab).</summary>
public static class SetupTexts
{
    /// <summary>How often it was started, and when last.</summary>
    public static string Runs(Texts T, int count, DateTime? last) =>
        count == 0 ? T["Setups.Runs.Never"]
        : last is { } l ? T.Count("Setups.Runs.StartedLast", count, Local(T, l))
        : T.Count("Setups.Runs.Started", count);

    /// <summary>The options that are switched on, in a few words.</summary>
    public static string Options(Texts T, JobStartOptions options) => StartOptionsText.Summary(options).ToList() is { Count: > 0 } summary
        ? string.Join(" · ", summary.Select(part => T[part]))
        : T["Setups.Item.DefaultOptions"];

    public static string Local(Texts T, DateTime utc) => DateText.OfUtc(T, utc);
}
