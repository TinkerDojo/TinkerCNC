using System.Globalization;

namespace TinkerCNC.Web.Localization;

/// <summary>
/// A day and time as people say it, in the dashboard's language: today and yesterday by name, other days of this year
/// as day and month, older ones as a short date. Times are on the 24-hour clock, as everywhere in the dashboard.
/// </summary>
public static class DateText
{
    private const string Time = "HH:mm";

    /// <param name="local">A time on this computer's clock (a machine's file dates are taken as that too).</param>
    /// <param name="now">The moment it is said at; null: now.</param>
    public static string Of(Texts T, DateTime local, DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        var time = local.ToString(Time, CultureInfo.InvariantCulture);
        if (local.Date == today) return T["Common.Today", time];
        if (local.Date == today.AddDays(-1)) return T["Common.Yesterday", time];
        var culture = T.Culture;
        return local.Year == today.Year
            ? $"{local.ToString(culture.DateTimeFormat.MonthDayPattern, culture)}, {time}"
            : local.ToString(culture.DateTimeFormat.ShortDatePattern, culture);
    }

    public static string OfUtc(Texts T, DateTime utc) => Of(T, utc.ToLocalTime());
}
