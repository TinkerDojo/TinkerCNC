using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TinkerCNC.Tests;

/// <summary>
/// The looks of the dashboard (src/TinkerCNC.Web/Components/Shared/Look.cs): every one of them can be read, in light
/// and in dark. The tests do not reference the web project, so the looks are read from its source, as the
/// translation tests read the keys.
/// </summary>
public sealed partial class LookTests
{
    private static readonly string Source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "TinkerCNC.Web", "Components", "Shared", "Look.cs"));

    /// <summary>A look as the source writes it: <c>new("id", "Name", …, new Tones(…), new Tones(…))</c>.</summary>
    [GeneratedRegex("""new\("(?<id>[a-z]+)",\s*"[^"]+",[^\n]*\n\s*new Tones\((?<light>[^)]*)\),\s*new Tones\((?<dark>[^)]*)\)\)""")]
    private static partial Regex LookPattern();

    [GeneratedRegex("""(?<name>[A-Za-z]+):\s*"(?<color>#[0-9A-Fa-f]{6})"|(?<name>[A-Za-z]+):\s*(?<constant>Orange|Ink|Paper)""")]
    private static partial Regex TonePattern();

    [GeneratedRegex("""(?<name>Orange|Ink|Paper)\s*=\s*"(?<color>#[0-9A-Fa-f]{6})["]""")]
    private static partial Regex ConstantPattern();

    private static readonly IReadOnlyDictionary<string, string> Constants =
        ConstantPattern().Matches(Source).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["color"].Value);

    private static readonly IReadOnlyDictionary<(string Id, bool Dark), IReadOnlyDictionary<string, string>> Looks = Read();

    private static Dictionary<(string, bool), IReadOnlyDictionary<string, string>> Read()
    {
        var looks = new Dictionary<(string, bool), IReadOnlyDictionary<string, string>>();
        foreach (Match look in LookPattern().Matches(Source))
        {
            looks[(look.Groups["id"].Value, false)] = Tones(look.Groups["light"].Value);
            looks[(look.Groups["id"].Value, true)] = Tones(look.Groups["dark"].Value);
        }
        return looks;
    }

    private static Dictionary<string, string> Tones(string written) =>
        TonePattern().Matches(written).ToDictionary(
            m => m.Groups["name"].Value,
            m => m.Groups["color"].Success ? m.Groups["color"].Value : Constants[m.Groups["constant"].Value]);

    public static TheoryData<string, bool> Each()
    {
        var each = new TheoryData<string, bool>();
        foreach (var (id, dark) in Looks.Keys) each.Add(id, dark);
        return each;
    }

    [Fact]
    public void There_are_five_looks_each_in_light_and_dark()
    {
        Assert.Equal(["ember", "indigo", "primer", "sage", "studio"], Looks.Keys.Select(look => look.Id).Distinct().Order());
        Assert.Equal(10, Looks.Count);
        Assert.All(Looks.Values, tones => Assert.Equal(18, tones.Count));
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void Words_can_be_read_on_what_they_stand_on(string id, bool dark)
    {
        var tones = Looks[(id, dark)];

        // 4.5 to 1 is what small text needs (WCAG AA); 3 to 1 is enough for a sign that only has to be seen.
        AssertReadable(tones, "Text", "Card", 4.5, "text on a card");
        AssertReadable(tones, "Text", "Ground", 4.5, "text on the ground");
        AssertReadable(tones, "Muted", "Card", 4.5, "muted text on a card");
        AssertReadable(tones, "Muted", "Ground", 4.5, "muted text on the ground");
        AssertReadable(tones, "Muted", "Sunk", 4.0, "muted text on a chip");
        AssertReadable(tones, "OnPrimary", "Primary", 4.5, "words on a button");
        AssertReadable(tones, "OnAccent", "Accent", 4.5, "words on the accent");
        AssertReadable(tones, "Accent", "Card", 4.5, "a link on a card");
        AssertReadable(tones, "Accent", "Ground", 4.5, "a link on the ground");
        AssertReadable(tones, "Primary", "Card", 4.5, "a text button on a card");
        AssertReadable(tones, "OnBar", "Bar", 4.5, "words on the bar");
        AssertReadable(tones, "OnNav", "Nav", 4.5, "the list of pages");
        AssertReadable(tones, "NavNow", "Nav", 4.5, "the page one is on");
        AssertReadable(tones, "NavAccent", "Nav", 3.0, "its mark");
        AssertReadable(tones, "NavIcon", "Nav", 3.0, "the icons of the pages");
    }

    private static void AssertReadable(IReadOnlyDictionary<string, string> tones, string words, string ground, double atLeast, string what)
    {
        var contrast = Contrast(tones[words], tones[ground]);
        Assert.True(contrast >= atLeast, $"{what}: {tones[words]} on {tones[ground]} is {contrast:0.00} to 1, and {atLeast} is needed.");
    }

    private static double Contrast(string one, string other)
    {
        var (lighter, darker) = (Math.Max(Luminance(one), Luminance(other)), Math.Min(Luminance(one), Luminance(other)));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(string color)
    {
        static double Part(string color, int at)
        {
            var value = Convert.ToInt32(color.Substring(at, 2), 16) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(color, 1) + 0.7152 * Part(color, 3) + 0.0722 * Part(color, 5);
    }

    private static string RepositoryRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
