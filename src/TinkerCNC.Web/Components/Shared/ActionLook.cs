using MudBlazor;

namespace TinkerCNC.Web.Components.Shared;

/// <summary>
/// How a button looks that the host describes in a word (the answers of a notification): the one that goes on is
/// filled, any other has an edge.
/// </summary>
public sealed record ActionLook(Variant Variant, Color Color)
{
    private static readonly ActionLook Plain = new(Variant.Outlined, Color.Default);

    private static readonly IReadOnlyDictionary<string, ActionLook> ByName = new Dictionary<string, ActionLook>
    {
        ["btn-primary"] = new(Variant.Filled, Color.Primary),
        ["btn-light"] = Plain,
    };

    public static ActionLook Named(string? name) => ByName.GetValueOrDefault(name ?? "", Plain);
}
