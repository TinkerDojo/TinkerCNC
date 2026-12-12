using Microsoft.Data.Sqlite;
using TinkerCNC.Jobs;
using TinkerCNC.Storage;

namespace TinkerCNC.Recovery;

/// <summary>
/// The <c>job_snapshots</c> table of the app's database (<see cref="AppDatabase"/>): one row per machine, with the
/// heights of its height map, if any, in <c>job_snapshot_heights</c> (one row per point).
/// </summary>
public sealed class JobSnapshotRepository(AppDatabase database)
{
    private const string Columns =
        "machine, file_name, md5, line, line_count, work_zero_x, work_zero_y, work_zero_z, leveled, recorded_utc, " +
        "height_map_x, height_map_y, height_map_width, height_map_depth, height_map_columns, height_map_rows, tool, tool_length_offset";

    public JobSnapshot? Get(string machine)
    {
        var snapshot = database.Query($"SELECT {Columns} FROM job_snapshots WHERE machine = $machine", Read, ("$machine", machine))
            .FirstOrDefault();
        if (snapshot is not { Snapshot: var found, Area: { } area }) return snapshot?.Snapshot;
        var heights = database.Query(
            "SELECT height FROM job_snapshot_heights WHERE machine = $machine ORDER BY row_index, column_index",
            r => r.GetDouble(0), ("$machine", machine));
        return heights.Count == area.PointCount ? found with { HeightMap = new MeasuredHeightMap(area, heights) } : found;
    }

    /// <summary>Replaces the machine's snapshot.</summary>
    public void Save(JobSnapshot snapshot)
    {
        var area = snapshot.HeightMap?.Area;
        var heights = snapshot.HeightMap?.Heights ?? [];
        var points = Enumerable.Range(0, heights.Count).Select(i => $"($machine, $c{i}, $r{i}, $h{i})").ToList();
        database.Execute($"""
            BEGIN;
            INSERT INTO job_snapshots ({Columns})
            VALUES ($machine, $file, $md5, $line, $count, $x, $y, $z, $leveled, $utc, $mapX, $mapY, $mapWidth, $mapDepth, $mapColumns, $mapRows, $tool, $toolLength)
            ON CONFLICT (machine) DO UPDATE SET
                file_name = excluded.file_name, md5 = excluded.md5, line = excluded.line, line_count = excluded.line_count,
                work_zero_x = excluded.work_zero_x, work_zero_y = excluded.work_zero_y, work_zero_z = excluded.work_zero_z,
                leveled = excluded.leveled, recorded_utc = excluded.recorded_utc,
                height_map_x = excluded.height_map_x, height_map_y = excluded.height_map_y,
                height_map_width = excluded.height_map_width, height_map_depth = excluded.height_map_depth,
                height_map_columns = excluded.height_map_columns, height_map_rows = excluded.height_map_rows,
                tool = excluded.tool, tool_length_offset = excluded.tool_length_offset;
            DELETE FROM job_snapshot_heights WHERE machine = $machine;
            {(points.Count > 0 ? $"INSERT INTO job_snapshot_heights (machine, column_index, row_index, height) VALUES {string.Join(", ", points)};" : "")}
            COMMIT;
            """,
        [
            ("$machine", snapshot.Machine), ("$file", snapshot.FileName), ("$md5", snapshot.Md5), ("$line", snapshot.Line),
            ("$count", snapshot.LineCount), ("$x", Zero(snapshot, 0)), ("$y", Zero(snapshot, 1)), ("$z", Zero(snapshot, 2)),
            ("$leveled", snapshot.Leveled ? 1L : 0L), ("$utc", AppDatabase.Time(snapshot.RecordedUtc)),
            ("$mapX", AppDatabase.Nullable(area?.OriginX)), ("$mapY", AppDatabase.Nullable(area?.OriginY)),
            ("$mapWidth", AppDatabase.Nullable(area?.Width)), ("$mapDepth", AppDatabase.Nullable(area?.Depth)),
            ("$mapColumns", AppDatabase.Nullable(area?.Columns)), ("$mapRows", AppDatabase.Nullable(area?.Rows)),
            ("$tool", AppDatabase.Nullable(snapshot.Tool?.Tool)), ("$toolLength", AppDatabase.Nullable(snapshot.Tool?.OffsetMm)),
            .. heights.SelectMany((height, i) => new (string, object)[]
            {
                ($"$c{i}", i % area!.Columns), ($"$r{i}", i / area.Columns), ($"$h{i}", height),
            }),
        ]);
    }

    public void Delete(string machine) => database.Execute("""
        DELETE FROM job_snapshots WHERE machine = $machine;
        DELETE FROM job_snapshot_heights WHERE machine = $machine;
        """, ("$machine", machine));

    private static object Zero(JobSnapshot snapshot, int axis) => AppDatabase.Nullable(snapshot.WorkZero?[axis]);

    /// <summary>A row, with the area of its height map (whose heights are in another table) when it has one.</summary>
    private sealed record Row(JobSnapshot Snapshot, HeightMapArea? Area);

    private static Row Read(SqliteDataReader r) => new(
        new JobSnapshot(
            r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4),
            r.IsDBNull(5) || r.IsDBNull(6) || r.IsDBNull(7) ? null : [r.GetDouble(5), r.GetDouble(6), r.GetDouble(7)],
            r.GetInt64(8) == 1, AppDatabase.ParseTime(r.GetString(9)),
            Tool: r.IsDBNull(16) || r.IsDBNull(17) ? null : new ToolLength(r.GetInt32(16), r.GetDouble(17))),
        Enumerable.Range(10, 6).Any(r.IsDBNull)
            ? null
            : new HeightMapArea(r.GetDouble(10), r.GetDouble(11), r.GetDouble(12), r.GetDouble(13), r.GetInt32(14), r.GetInt32(15)));
}
