namespace TinkerCNC.Web.Components.Job;

/// <summary>Stable colour per tool number, so a tool keeps its colour across the timeline, legend and viewer.</summary>
public static class ToolPalette
{
    private const string NoTool = "#7a7f99";

    // The colours stand on the dark ground of the 3D views and the timeline, in every look: they only have to be
    // told apart there, and from the look's own accent.
    private static readonly string[] Colors =
    {
        "#cfbe9e", "#3fa7ff", "#3ccf8e", "#c678dd", "#f5c04a", "#ff6b81",
        "#2ec4b6", "#9b8cff", "#ff9f68", "#7bd389", "#e5c07b", "#56b6c2",
    };

    public static string ColorFor(int? tool) => tool is { } n ? Colors[Math.Abs(n) % Colors.Length] : NoTool;
}
