using TinkerCNC.Host;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>The order a list of setups is shown in.</summary>
public enum SetupSort { LastUsed, Name }

/// <summary>How each <see cref="SetupSort"/> is called and puts the setups in order.</summary>
public sealed record SetupOrder(Text Label, Func<IEnumerable<SetupEntry>, IEnumerable<SetupEntry>> Apply)
{
    public static readonly IReadOnlyDictionary<SetupSort, SetupOrder> All = new Dictionary<SetupSort, SetupOrder>
    {
        // as the library lists them
        [SetupSort.LastUsed] = new(Texts.Of("Setups.List.Sort.LastUsed"), setups => setups),
        [SetupSort.Name] = new(Texts.Of("Setups.List.Sort.Name"), setups => setups.OrderBy(e => e.Setup.Name, StringComparer.CurrentCultureIgnoreCase)),
    };
}
