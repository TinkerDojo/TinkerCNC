using System.Globalization;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>Where the setups pages are.</summary>
public static class SetupLinks
{
    /// <summary>The list of setups.</summary>
    public const string List = "setups";

    /// <summary>One setup's page.</summary>
    public static string Of(long id) => List + "/" + id.ToString(CultureInfo.InvariantCulture);
}
