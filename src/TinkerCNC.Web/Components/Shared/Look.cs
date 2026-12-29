using System.Globalization;
using MudBlazor;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Shared;

/// <summary>
/// The colours of one look in light or in dark, by what they are for. Everything the dashboard shows takes its colours
/// from these: the controls through the theme made of them (<see cref="Look.ThemeOf"/>), the frame and the pages'
/// own styles through a few variables (LookStyle.razor).
/// </summary>
/// <param name="Primary">What is pressed to go on: a filled button, a ticked box.</param>
/// <param name="OnPrimary">Words on it.</param>
/// <param name="Accent">A link, a badge, what is chosen. Readable as words on <paramref name="Card"/>.</param>
/// <param name="OnAccent">Words on it.</param>
/// <param name="Ground">Behind the cards.</param>
/// <param name="Sunk">A step darker than the ground: a chip, a piece of code, a hint.</param>
/// <param name="Card">A card, a dialog, a menu.</param>
/// <param name="Bar">The bar at the top.</param>
/// <param name="OnBar">Words and icons on it.</param>
/// <param name="Nav">The list of pages at the left.</param>
/// <param name="OnNav">Its words.</param>
/// <param name="NavIcon">Its icons.</param>
/// <param name="NavNow">The words of the page one is on.</param>
/// <param name="NavAccent">Its icon and edge: the accent as it reads on <paramref name="Nav"/>.</param>
/// <param name="Text">Words on ground and card.</param>
/// <param name="Muted">Words that stand back.</param>
/// <param name="Line">A thin line: the edge of a card, between rows.</param>
/// <param name="FieldLine">The edge of a field, which has to be seen.</param>
public sealed record Tones(
    string Primary, string OnPrimary, string Accent, string OnAccent,
    string Ground, string Sunk, string Card,
    string Bar, string OnBar, string Nav, string OnNav, string NavIcon, string NavNow, string NavAccent,
    string Text, string Muted, string Line, string FieldLine);

/// <summary>
/// One look the user can choose in the settings: its name (a name, the same in every language), what it is like, and
/// its colours in light and in dark.
/// </summary>
public sealed record LookTheme(string Id, string Name, Text About, Tones Light, Tones Dark)
{
    public Tones Of(bool dark) => dark ? Dark : Light;
}

/// <summary>
/// The looks of the dashboard. Each is a set of colours for light and for dark; the shapes, the typeface (Outfit,
/// which comes with the app, wwwroot/fonts) and the colours of states (done, to look at, wrong) are the same in all
/// of them. They follow what widely used web apps do: a ground of greys that takes most of the window, with a slight
/// tint that goes with the accent; one accent, used for what can be pressed and what is chosen; and words that can
/// be read (4.5 to 1 against what they stand on; LookTests holds every look to it). The brand's orange stays the
/// app's own mark in each of them.
/// </summary>
public static class Look
{
    /// <summary>The brand's orange, as the mark shows it.</summary>
    public const string Orange = "#F5501B";

    /// <summary>The brand's beige: what the mark draws on the orange.</summary>
    public const string Beige = "#E6D5B7";

    /// <summary>Near-black and near-white, for words on a colour of any kind.</summary>
    public const string Ink = "#18181B", Paper = "#FAFAFA";

    public static readonly IReadOnlyList<LookTheme> All =
    [
        new("indigo", "Indigo", Texts.Of("Pages.Appearance.Indigo"),
            new Tones(
                Primary: "#5059C9", OnPrimary: "#FFFFFF", Accent: "#5059C9", OnAccent: "#FFFFFF",
                Ground: "#F4F5F8", Sunk: "#E9EAEF", Card: "#FFFFFF",
                Bar: "#F4F5F8", OnBar: "#1C1D22", Nav: "#F4F5F8", OnNav: "#3C3F46", NavIcon: "#6B6F76", NavNow: "#1C1D22", NavAccent: "#5059C9",
                Text: "#1C1D22", Muted: "#62666D", Line: "#E3E4E9", FieldLine: "#C5C7CF"),
            new Tones(
                Primary: "#8B8AFF", OnPrimary: "#0B0B14", Accent: "#8B8AFF", OnAccent: "#0B0B14",
                Ground: "#08090A", Sunk: "#1C1D20", Card: "#111214",
                Bar: "#08090A", OnBar: "#F7F8F8", Nav: "#08090A", OnNav: "#D0D2D6", NavIcon: "#8A8F98", NavNow: "#FFFFFF", NavAccent: "#8B8AFF",
                Text: "#F7F8F8", Muted: "#9A9FA8", Line: "#23252A", FieldLine: "#3A3D44")),

        new("studio", "Studio", Texts.Of("Pages.Appearance.Studio"),
            new Tones(
                Primary: "#2563EB", OnPrimary: "#FFFFFF", Accent: "#2563EB", OnAccent: "#FFFFFF",
                Ground: "#F1F5F9", Sunk: "#E2E8F0", Card: "#FFFFFF",
                Bar: "#0F172A", OnBar: "#F1F5F9", Nav: "#0F172A", OnNav: "#CBD5E1", NavIcon: "#94A3B8", NavNow: "#FFFFFF", NavAccent: "#60A5FA",
                Text: "#0F172A", Muted: "#475569", Line: "#E2E8F0", FieldLine: "#B4C0D0"),
            new Tones(
                Primary: "#60A5FA", OnPrimary: "#0B1120", Accent: "#60A5FA", OnAccent: "#0B1120",
                Ground: "#0B1120", Sunk: "#1E293B", Card: "#141D32",
                Bar: "#0F172A", OnBar: "#F1F5F9", Nav: "#0F172A", OnNav: "#CBD5E1", NavIcon: "#94A3B8", NavNow: "#FFFFFF", NavAccent: "#60A5FA",
                Text: "#E6EBF2", Muted: "#94A3B8", Line: "#243044", FieldLine: "#3D4C66")),

        new("primer", "Primer", Texts.Of("Pages.Appearance.Primer"),
            new Tones(
                Primary: "#1A7F37", OnPrimary: "#FFFFFF", Accent: "#0969DA", OnAccent: "#FFFFFF",
                Ground: "#F6F8FA", Sunk: "#EAEEF2", Card: "#FFFFFF",
                Bar: "#FFFFFF", OnBar: "#1F2328", Nav: "#F6F8FA", OnNav: "#3A4148", NavIcon: "#59636E", NavNow: "#1F2328", NavAccent: "#0969DA",
                Text: "#1F2328", Muted: "#59636E", Line: "#D8DEE4", FieldLine: "#B9C2CC"),
            new Tones(
                Primary: "#2EA043", OnPrimary: "#04120A", Accent: "#4493F8", OnAccent: "#04101F",
                Ground: "#0D1117", Sunk: "#212830", Card: "#151B23",
                Bar: "#010409", OnBar: "#F0F6FC", Nav: "#010409", OnNav: "#C9D1D9", NavIcon: "#9198A1", NavNow: "#FFFFFF", NavAccent: "#4493F8",
                Text: "#F0F6FC", Muted: "#9198A1", Line: "#2F353D", FieldLine: "#4A525C")),

        new("sage", "Sage", Texts.Of("Pages.Appearance.Sage"),
            new Tones(
                Primary: "#047857", OnPrimary: "#FFFFFF", Accent: "#047857", OnAccent: "#FFFFFF",
                Ground: "#F2F5F3", Sunk: "#E5EAE7", Card: "#FFFFFF",
                Bar: "#FFFFFF", OnBar: "#1A211E", Nav: "#FFFFFF", OnNav: "#3B4440", NavIcon: "#5F6563", NavNow: "#1A211E", NavAccent: "#047857",
                Text: "#1A211E", Muted: "#5A615E", Line: "#DEE4E0", FieldLine: "#BCC5C0"),
            new Tones(
                Primary: "#34D399", OnPrimary: "#06150F", Accent: "#34D399", OnAccent: "#06150F",
                Ground: "#0F1211", Sunk: "#232827", Card: "#171A19",
                Bar: "#131615", OnBar: "#ECEEED", Nav: "#131615", OnNav: "#CBD1CE", NavIcon: "#9AA39F", NavNow: "#FFFFFF", NavAccent: "#34D399",
                Text: "#ECEEED", Muted: "#A3ACA8", Line: "#272C2A", FieldLine: "#434A47")),

        new("ember", "Ember", Texts.Of("Pages.Appearance.Ember"),
            new Tones(
                Primary: "#C43A0A", OnPrimary: "#FFFFFF", Accent: "#C43A0A", OnAccent: "#FFFFFF",
                Ground: "#F5F5F6", Sunk: "#ECECEE", Card: "#FFFFFF",
                Bar: "#FFFFFF", OnBar: Ink, Nav: "#FFFFFF", OnNav: "#3F3F46", NavIcon: "#71717A", NavNow: Ink, NavAccent: "#C43A0A",
                Text: Ink, Muted: "#62626B", Line: "#E4E4E7", FieldLine: "#C4C4CC"),
            new Tones(
                Primary: "#FF6A3D", OnPrimary: "#1A0A04", Accent: "#FF6A3D", OnAccent: "#1A0A04",
                Ground: "#0F0F11", Sunk: "#222226", Card: Ink,
                Bar: "#131316", OnBar: "#F4F4F5", Nav: "#131316", OnNav: "#D4D4D8", NavIcon: "#A1A1AA", NavNow: "#FFFFFF", NavAccent: "#FF6A3D",
                Text: "#F4F4F5", Muted: "#A1A1AA", Line: "#2A2A2F", FieldLine: "#45454D")),
    ];

    /// <summary>The look a new installation starts with.</summary>
    public static LookTheme First => All[0];

    /// <summary>The look of that id; the first one when there is none of it (a file from a later version).</summary>
    public static LookTheme Of(string? id) => All.FirstOrDefault(look => look.Id == id) ?? First;

    private static readonly Dictionary<string, MudTheme> Themes = All.ToDictionary(look => look.Id, Make);

    /// <summary>The look as a theme of the window's controls.</summary>
    public static MudTheme ThemeOf(LookTheme look) => Themes[look.Id];

    private static readonly string[] Outfit = ["Outfit", "system-ui", "-apple-system", "Segoe UI", "Roboto", "Helvetica Neue", "Arial", "sans-serif"];

    /// <summary>A colour seen through: "rgba(r,g,b,a)" of #RRGGBB.</summary>
    public static string Faint(string color, double alpha) => string.Create(CultureInfo.InvariantCulture,
        $"rgba({Convert.ToInt32(color[1..3], 16)},{Convert.ToInt32(color[3..5], 16)},{Convert.ToInt32(color[5..7], 16)},{alpha:0.##})");

    private static MudTheme Make(LookTheme look) => new()
    {
        PaletteLight = Fill(new PaletteLight
        {
            Info = "#2563EB", Success = "#15803D", Warning = "#A16207", Error = "#CF222E",
            OverlayDark = "rgba(15,15,20,0.45)",
        }, look.Light),
        PaletteDark = Fill(new PaletteDark
        {
            Info = "#60A5FA", InfoContrastText = Ink, Success = "#4ADE80", SuccessContrastText = Ink,
            Warning = "#FBBF24", WarningContrastText = Ink, Error = "#F87171", ErrorContrastText = Ink,
            OverlayDark = "rgba(0,0,0,0.65)",
        }, look.Dark),
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Outfit, FontSize = ".9rem", LineHeight = "1.5", LetterSpacing = "0" },
            H1 = new H1Typography { FontFamily = Outfit, FontSize = "1.7rem", FontWeight = "700", LineHeight = "1.15", LetterSpacing = "-.01em" },
            H2 = new H2Typography { FontFamily = Outfit, FontSize = "1.6rem", FontWeight = "700", LineHeight = "1.15", LetterSpacing = "0" },
            H3 = new H3Typography { FontFamily = Outfit, FontSize = "1.35rem", FontWeight = "700", LineHeight = "1.2", LetterSpacing = "0" },
            H4 = new H4Typography { FontFamily = Outfit, FontSize = "1.2rem", FontWeight = "600", LineHeight = "1.25", LetterSpacing = "0" },
            H5 = new H5Typography { FontFamily = Outfit, FontSize = "1.05rem", FontWeight = "600", LineHeight = "1.3", LetterSpacing = "0" },
            H6 = new H6Typography { FontFamily = Outfit, FontSize = "1rem", FontWeight = "600", LineHeight = "1.35", LetterSpacing = "0" },
            Subtitle1 = new Subtitle1Typography { FontFamily = Outfit, FontSize = ".9rem", FontWeight = "400", LetterSpacing = "0" }, // what a field is written in
            Subtitle2 = new Subtitle2Typography { FontFamily = Outfit, FontSize = ".875rem", FontWeight = "600", LetterSpacing = "0" },
            Body1 = new Body1Typography { FontFamily = Outfit, FontSize = ".9rem", LineHeight = "1.5", LetterSpacing = "0" },
            Body2 = new Body2Typography { FontFamily = Outfit, FontSize = ".825rem", LineHeight = "1.45", LetterSpacing = "0" },
            Button = new ButtonTypography { FontFamily = Outfit, FontSize = ".875rem", FontWeight = "500", TextTransform = "none", LetterSpacing = "0" },
            Caption = new CaptionTypography { FontFamily = Outfit, FontSize = ".775rem", LineHeight = "1.4", LetterSpacing = "0" },
            Overline = new OverlineTypography { FontFamily = Outfit, FontSize = ".8rem", FontWeight = "600", LineHeight = "1.5", LetterSpacing = "0" },
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "8px",
            DrawerWidthLeft = "228px",
            DrawerWidthRight = "420px",
            AppbarHeight = "56px",
        },
    };

    private static T Fill<T>(T palette, Tones tones) where T : Palette
    {
        palette.Primary = tones.Primary;
        palette.PrimaryContrastText = tones.OnPrimary;
        palette.Secondary = tones.Accent;
        palette.SecondaryContrastText = tones.OnAccent;
        palette.Tertiary = tones.Muted;
        palette.TertiaryContrastText = tones.Card;
        palette.Dark = tones.Text;
        palette.DarkContrastText = tones.Card;
        palette.Background = tones.Ground;
        palette.BackgroundGray = tones.Sunk;
        palette.Surface = tones.Card;
        palette.AppbarBackground = tones.Bar;
        palette.AppbarText = tones.OnBar;
        palette.DrawerBackground = tones.Nav;
        palette.DrawerText = tones.OnNav;
        palette.DrawerIcon = tones.NavIcon;
        palette.TextPrimary = tones.Text;
        palette.TextSecondary = tones.Muted;
        palette.TextDisabled = Faint(tones.Text, 0.40);
        palette.ActionDefault = tones.Muted;
        palette.ActionDisabled = Faint(tones.Text, 0.30);
        palette.ActionDisabledBackground = Faint(tones.Text, 0.08);
        palette.LinesDefault = tones.Line;
        palette.LinesInputs = tones.FieldLine;
        palette.TableLines = tones.Line;
        palette.TableStriped = Faint(tones.Text, 0.02);
        palette.TableHover = Faint(tones.Text, 0.04);
        palette.Divider = tones.Line;
        palette.DividerLight = tones.Line;
        palette.Skeleton = Faint(tones.Text, 0.08);
        return palette;
    }
}
