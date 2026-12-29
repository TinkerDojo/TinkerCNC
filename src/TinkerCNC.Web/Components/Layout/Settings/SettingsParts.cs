using MudBlazor;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Layout.Settings;

/// <summary>A part of the settings: its name in an address (<c>#settings-language</c>), its title, and what shows it.</summary>
public sealed record SettingsPart(string Id, Text Title, string Icon, Type Component);

/// <summary>The parts of the settings, in the order of their list; a new part only needs an entry here.</summary>
public static class SettingsParts
{
    public static readonly IReadOnlyList<SettingsPart> All =
    [
        new("notifications", Texts.Of("Layout.Settings.Notifications"), Icons.Material.Outlined.Notifications, typeof(NotificationsPart)),
        new("appearance", Texts.Of("Layout.Settings.Appearance"), Icons.Material.Outlined.Contrast, typeof(LookPart)),
        new("language", Texts.Of("Layout.Settings.Language"), Icons.Material.Outlined.Language, typeof(LanguagePart)),
        new("ai", Texts.Of("Layout.Settings.Ai"), Icons.Material.Outlined.SmartToy, typeof(AiPart)),
        new("about", Texts.Of("Layout.Settings.About"), Icons.Material.Outlined.Info, typeof(AboutPart)),
    ];

    /// <summary>The part of that name, or null.</summary>
    public static SettingsPart? Find(string? id) => All.FirstOrDefault(part => part.Id == id);

    /// <summary>What is added to an address to open the settings at a part.</summary>
    public static string Link(string id) => $"#settings-{id}";
}
