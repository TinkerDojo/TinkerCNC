using System.Globalization;

namespace TinkerCNC.Jobs;

/// <summary>
/// Reads the reply to <see cref="HeightMap.Show"/> (<c>M375.1</c>, firmware CartGridStrategy::print_bed_level). The
/// machine prints one of two layouts, depending on its configuration:
/// <list type="bullet">
/// <item>labelled (<c>human_readable</c>): one line per row, the farthest row first, each starting with its distance
/// from the corner in Y and <c>|</c>, then the heights; then a ruler and a line with every column's distance in X:
/// <code>
///   179.3030|   -0.2820    -0.2250 …
///     0.0000|    0.0004    -0.0465 …
///            -----+----------+-----
///            0.0000 20.0320 …
/// </code></item>
/// <item>plain: one line of heights per row, the corner's row first.</item>
/// </list>
/// A point not measured prints as <c>nan</c>.
/// </summary>
public static class HeightMapReport
{
    private const char RowLabelEnd = '|';

    /// <summary>How far a labelled distance may be off the area the start asked for (the machine prints 4 decimals).</summary>
    private const double LabelToleranceMm = 0.01;

    /// <summary>
    /// The map in the reply, for the grid the start asked the machine to probe; null when the reply is not such a
    /// map (another number of points, a labelled size that doesn't match, a point not measured, no map at all).
    /// </summary>
    /// <param name="reply">The reply's lines (several per string are fine).</param>
    public static MeasuredHeightMap? Read(IEnumerable<string> reply, HeightMapArea area)
    {
        var lines = reply.SelectMany(text => text.Split('\n')).Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var rows = lines.Any(line => line.Contains(RowLabelEnd)) ? LabelledRows(lines, area) : PlainRows(lines);
        if (rows is null || rows.Count != area.Rows || rows.Any(row => row.Length != area.Columns)) return null;
        var heights = rows.SelectMany(row => row).ToList();
        return heights.All(double.IsFinite) ? new MeasuredHeightMap(area, heights) : null;
    }

    /// <summary>The rows ordered from the corner, when the labels fit the area.</summary>
    private static List<double[]>? LabelledRows(List<string> lines, HeightMapArea area)
    {
        var labelled = new List<(double Y, double[] Heights)>();
        foreach (var line in lines.Where(line => line.Contains(RowLabelEnd)))
        {
            var bar = line.IndexOf(RowLabelEnd);
            if (Numbers(line[..bar]) is not [var y] || Numbers(line[(bar + 1)..]) is not { } heights) return null;
            labelled.Add((y, heights));
        }
        var columns = lines.Select(Numbers).LastOrDefault(numbers => numbers is { Length: > 0 });
        if (!Fits(labelled.Select(row => row.Y), area.Depth) || columns is null || !Fits(columns, area.Width)) return null;
        return labelled.OrderBy(row => row.Y).Select(row => row.Heights).ToList();
    }

    private static List<double[]> PlainRows(List<string> lines) => lines.Select(Numbers).OfType<double[]>().Where(row => row.Length > 0).ToList();

    /// <summary>The labels run from the corner (0) to the far edge.</summary>
    private static bool Fits(IEnumerable<double> labels, double size)
    {
        var values = labels.ToList();
        return values.Count > 0 && Math.Abs(values.Min()) <= LabelToleranceMm && Math.Abs(values.Max() - size) <= LabelToleranceMm;
    }

    /// <summary>Every word of the text as a number (<c>nan</c> included); null when one is not a number.</summary>
    private static double[]? Numbers(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var numbers = new double[words.Length];
        for (var i = 0; i < words.Length; i++)
            if (!double.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                return null;
        return numbers;
    }
}
