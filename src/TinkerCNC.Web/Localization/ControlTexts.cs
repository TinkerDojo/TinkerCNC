using Microsoft.Extensions.Localization;
using MudBlazor;
using TinkerCNC.Localization;

namespace TinkerCNC.Web.Localization;

/// <summary>
/// The words the dashboard's controls (MudBlazor) bring themselves, mostly what a screen reader says for a button
/// without words ("Close", "Clear"), in the language of this browser tab. Those listed here come from the language
/// files like every other text; a control's word that is not listed stays in the controls' own English.
/// </summary>
public sealed class ControlTexts(ILoggerFactory loggers, Texts texts) : DefaultLocalizationInterceptor(loggers)
{
    private static readonly IReadOnlyDictionary<string, Text> Known = new Dictionary<string, Text>
    {
        ["MudAlert_Close"] = Texts.Of("Common.Close"),
        ["MudChip_Close"] = Texts.Of("Common.Remove"),
        ["MudDialog_Close"] = Texts.Of("Common.Close"),
        ["MudSnackbar_Close"] = Texts.Of("Common.Close"),
        ["MudInput_Clear"] = Texts.Of("Common.Clear"),
        ["MudInput_Increment"] = Texts.Of("Common.Increase"),
        ["MudInput_Decrement"] = Texts.Of("Common.Decrease"),
        ["MudFormComponent_Required"] = Texts.Of("Common.Required"),
        ["MudTabs_ScrollLeft"] = Texts.Of("Common.ScrollBack"),
        ["MudTabs_ScrollRight"] = Texts.Of("Common.ScrollOn"),
    };

    public override LocalizedString Handle(string key, params object[] arguments) =>
        Known.TryGetValue(key, out var text) ? new LocalizedString(key, texts[text]) : base.Handle(key, arguments);
}
