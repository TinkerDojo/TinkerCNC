using System.Globalization;
using System.Text;

namespace TinkerCNC.Simulator;

/// <summary>
/// The height map of auto leveling as the simulator makes it up: <c>M495 … A B I J H</c> "probes" a gently tilted
/// and waved surface over A × B mm from the program's corner. Like the firmware it lives in memory only (a restart of
/// the simulator loses it, as a power cut does), shows as <c>O</c> in the status, prints with <c>M375.1</c> and is
/// forgotten with <c>M370</c>.
/// </summary>
public sealed class SimHeightMap
{
    private readonly object _gate = new();
    private (double Width, double Depth, double[,] Heights)? _map;

    /// <summary>The status field <c>O</c> (largest deviation) while a map is on; null otherwise.</summary>
    public string? StatusField
    {
        get
        {
            lock (_gate)
            {
                if (_map is not { Heights: var heights }) return null;
                var largest = heights.Cast<double>().Max(Math.Abs);
                return string.Create(CultureInfo.InvariantCulture, $"O:{largest:0.000}");
            }
        }
    }

    /// <summary>Probes a grid of <paramref name="columns"/> × <paramref name="rows"/> points over width × depth mm.</summary>
    public void Probe(double width, double depth, int columns, int rows)
    {
        var heights = new double[columns, rows];
        for (var c = 0; c < columns; c++)
            for (var r = 0; r < rows; r++)
            {
                var (x, y) = (width * c / (columns - 1), depth * r / (rows - 1));
                heights[c, r] = Math.Round(0.002 * x - 0.0015 * y + 0.05 * Math.Sin(x / 20) * Math.Cos(y / 30), 4);
            }
        lock (_gate) _map = (width, depth, heights);
    }

    public void Clear()
    {
        lock (_gate) _map = null;
    }

    /// <summary>
    /// The reply to <c>M375.1</c> in the firmware's labelled layout (CartGridStrategy::print_bed_level,
    /// <c>human_readable</c>): the farthest row first, each with its distance in Y; then every column's distance in X.
    /// Nothing but <c>ok</c> without a map.
    /// </summary>
    public IReadOnlyList<string> Report()
    {
        lock (_gate)
        {
            if (_map is not var (width, depth, heights)) return [];
            var (columns, rows) = (heights.GetLength(0), heights.GetLength(1));
            var lines = new List<string>();
            for (var r = rows - 1; r >= 0; r--)
            {
                var row = new StringBuilder(F("{0,10:0.0000}|", depth * r / (rows - 1)));
                for (var c = 0; c < columns; c++) row.Append(F("{0,10:0.0000} ", heights[c, r]));
                lines.Add(row.ToString());
            }
            lines.Add("           " + string.Concat(Enumerable.Repeat("-----+-----", columns)));
            lines.Add("           " + string.Concat(Enumerable.Range(0, columns).Select(c => F("{0:0.0000} ", width * c / (columns - 1)))));
            return lines;
        }
    }

    private static string F(string format, double value) => string.Format(CultureInfo.InvariantCulture, format, value);
}
