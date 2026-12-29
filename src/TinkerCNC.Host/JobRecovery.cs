using System.Collections.Concurrent;
using System.Text;
using Microsoft.Data.Sqlite;
using TinkerCNC.GCode;
using TinkerCNC.Host.Notifications;
using TinkerCNC.Jobs;
using TinkerCNC.Recovery;

namespace TinkerCNC.Host;

/// <summary>
/// Keeps where a machine's job is (<see cref="JobSnapshot"/>), so it can be resumed at that line after an emergency
/// stop, an alarm or the machine switched off, also after the app was closed (<see cref="JobControl.LoadResume"/>):
/// every <see cref="Interval"/> while the job runs, and at once with the last line seen when it ends early. A job
/// that runs to its end leaves none. The program itself is kept in the program cache (by MD5).
/// <para>
/// A job that runs with a height map keeps that too, since the machine forgets it when switched off: once the program
/// itself runs (the grid is probed before it), the map is read from the machine (<see cref="HeightMapReader"/>) and
/// stored at once. A job started here without probing anew runs on the map of the job before, while the machine still
/// follows one. A job found running that was not started just now (the connection came back, the app was started
/// again) is the kept job going on when it is that program, further on, on a machine that still follows a map: it
/// keeps that job's map, which nothing else tells any more.
/// </para>
/// <para>A resume that measures its tool again says what it found (<see cref="ResumeToolReport"/>).</para>
/// </summary>
public sealed class JobRecovery : IDisposable
{
    /// <summary>How often the line is stored while a job runs: at most this much of a job has to run again.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly MachineSession _session;
    private readonly JobTracker _tracker;
    private readonly JobControl _control;
    private readonly GCodeCache _cache;
    private readonly JobSnapshotRepository _repository;
    private readonly ResumeToolReport _toolReport;
    private GCodeAnalysis? _program;
    private string? _md5;
    private DateTime _savedUtc;
    private DateTime _startedUtc;
    private bool _wasPlaying;
    private bool _leveled;
    private int? _lastLine; // the last line seen running, for an end the tracker does not see (the connection lost)
    private readonly object _saving = new(); // the height map is stored from the reader's thread
    private int _job; // counts the jobs, so a map read for one is not kept for the next
    private LevelingGrid? _grid; // the grid the running job's start probes, until its map is read
    private MeasuredHeightMap? _heightMap;
    private int _mapReads;
    private JobSnapshot? _keptJob; // the job kept when one was found running that was not started here, until that job's program is known

    /// <summary>How often the map of a job is asked for at most (a reply that is not the map, the connection busy).</summary>
    private const int MaxMapReads = 3;

    /// <summary>The program's cutting area and the points the start probes it with.</summary>
    private sealed record LevelingGrid(ToolpathBounds Program, int Columns, int Rows);

    public JobRecovery(MachineSession session, JobTracker tracker, JobControl control, GCodeCache cache, JobSnapshotRepository repository,
        MachineNotifications notifications)
    {
        _session = session;
        _tracker = tracker; // subscribed to the session before this, so its view of a job that ended is up to date here
        _control = control;
        _cache = cache;
        _repository = repository;
        _toolReport = new ResumeToolReport(session, tracker, control, notifications);
        Snapshot = Load();
        _session.Changed += OnSessionChanged;
    }

    public event Action? Changed;

    /// <summary>Where the last job that did not run to its end stopped; null when there is none.</summary>
    public JobSnapshot? Snapshot { get; private set; }

    /// <summary>The program of <see cref="Snapshot"/>, from the program cache; null when it is gone.</summary>
    public GCodeAnalysis? SnapshotProgram => Snapshot is { } snapshot ? _cache.Find(snapshot.Md5) : null;

    /// <summary>
    /// The stopped job that is offered for a resume. While a job runs there is none: what is kept then is that job's
    /// own line.
    /// </summary>
    /// <exception cref="LocalizedException">There is none, or a job is running or being started.</exception>
    public JobSnapshot Offered
    {
        get
        {
            _control.RequirePreparing();
            return Snapshot ?? throw new LocalizedException(HostTexts.Of("Resume.NoneKept"));
        }
    }

    /// <summary>
    /// Chooses the stopped job for a resume at the line it was last seen at (<see cref="JobControl.LoadResumeAsync(JobSnapshot, GCodeAnalysis)"/>):
    /// the copy is made and stands on the Job card; nothing is sent to the machine before it is started.
    /// </summary>
    /// <exception cref="LocalizedException">There is none, its program is gone, or it can't be resumed as things are.</exception>
    public Task LoadAsync()
    {
        var stopped = Offered;
        return _control.LoadResumeAsync(stopped, SnapshotProgram ?? throw new LocalizedException(HostTexts.Of("Resume.ProgramGone")));
    }

    /// <summary>Forgets the stopped job: it will not be resumed.</summary>
    public void Discard()
    {
        Snapshot = null;
        Store(repository => repository.Delete(_session.Address));
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        _toolReport.Dispose();
    }

    // A lost connection ends the job here too: the last status (still "playing") stays with the session.
    private void OnSessionChanged()
    {
        var playing = _session.State == SessionState.Connected && _tracker.IsPlaying;
        if (playing && !_wasPlaying) OnJobStarted();
        if (playing && !_tracker.Preparing && _tracker.CurrentLine is > 0 and var line) _lastLine = line;
        if (!playing && _wasPlaying) OnJobEnded();
        _wasPlaying = playing;
        if (playing && _lastLine is not null) ReadHeightMap();
        if (playing && _lastLine is not null && DateTime.UtcNow - _savedUtc >= Interval) Save(_lastLine);
    }

    /// <summary>
    /// A job started here runs with the options of the start (the start is still waiting for it to play). It levels,
    /// or runs on the map of the job before when it measures nothing anew and the machine still follows that map;
    /// a resume has the map worked into its program and switches the machine's off.
    /// </summary>
    private void OnJobStarted()
    {
        var starting = _control.Phase == JobControlPhase.Starting;
        var options = _control.Options;
        var levels = starting && options.Leveling;
        var keepsMap = starting && !levels && _heightMap is not null && _control.Resuming is null
            && !HeightMap.OutdatedBy(options) && _session.Status?.FollowsHeightMap == true;
        _leveled = levels || keepsMap;
        if (!keepsMap) _heightMap = null;
        _keptJob = starting ? null : Snapshot;
        _grid = levels && _control.Program?.Bounds is { } program ? new LevelingGrid(program, options.LevelingPointsX, options.LevelingPointsY) : null;
        _mapReads = 0;
        _job++;
        _savedUtc = DateTime.MinValue;
        _startedUtc = DateTime.UtcNow;
        _lastLine = null; // probing first: no line of the program has run yet
    }

    /// <summary>Asks the machine for the map the job was leveled with, once the program runs (the grid is probed).</summary>
    private void ReadHeightMap()
    {
        if (_grid is not { } grid || _heightMap is not null || _mapReads >= MaxMapReads || _session.Status?.WorkZero is not { } zero) return;
        _mapReads++;
        var job = _job;
        var area = HeightMapArea.Of(grid.Program, zero, grid.Columns, grid.Rows);
        _grid = null; // one read at a time; a failed one gives it back
        _ = ReadHeightMapAsync(job, grid, area);
    }

    private async Task ReadHeightMapAsync(int job, LevelingGrid grid, HeightMapArea area)
    {
        MeasuredHeightMap? map = null;
        try
        {
            map = await HeightMapReader.ReadAsync(_session, area);
            if (map is null) _session.Note("Recovery: the machine's reply was not the height map of this job");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException or LocalizedException)
        {
            _session.Note($"Recovery: could not read the height map: {ex.Message}");
        }
        if (job != _job) return;
        if (map is null)
        {
            _grid = grid;
            return;
        }
        _heightMap = map;
        _session.Note(FormattableString.Invariant(
            $"Recovery: height map kept ({area.Columns} × {area.Rows} points, up to {map.LargestDeviation:0.###} mm)"));
        if (_lastLine is { } line) Save(line);
    }

    /// <summary>
    /// Ran to its end: nothing to resume. Anything else (an alarm, Stop, the connection lost): keep the last line it
    /// was seen at. The tracker's account of the end counts only when it is about this job.
    /// </summary>
    private void OnJobEnded()
    {
        var run = _tracker.LastRun is { EndedUtc: var ended } r && ended >= _startedUtc ? r : null;
        if (_session.State == SessionState.Connected && run is { EndedEarly: false, Alarm: false, LastLine: not null })
        {
            if (Snapshot is not null) Discard();
            return;
        }
        Save(run?.LastLine is > 0 ? run.LastLine : _lastLine);
    }

    /// <summary>Stores the line of the running program; nothing while the program or a line of it is not known yet.</summary>
    private void Save(int? line)
    {
        lock (_saving)
        {
            if (line is not > 0 || _tracker.Timeline?.Analysis is not { } program || Md5Of(program) is not { } md5) return;
            GoOnWithKeptJob(md5, line.Value);
            Snapshot = new JobSnapshot(_session.Address, _tracker.File?.FileName ?? "program.nc", md5, line.Value, program.LineCount,
                _session.Status?.WorkZero, _leveled, DateTime.UtcNow, _heightMap, _session.Status?.ToolLength);
            _savedUtc = Snapshot.RecordedUtc;
            Store(repository => repository.Save(Snapshot));
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the height map of the kept job for the job found running, once its program is known, when it is that job
    /// going on: the same program at the kept line or further, on a machine that still follows a height map.
    /// </summary>
    private void GoOnWithKeptJob(string md5, int line)
    {
        var kept = Interlocked.Exchange(ref _keptJob, null);
        if (kept is not { Leveled: true } || kept.Md5 != md5 || line < kept.Line || _session.Status?.FollowsHeightMap != true) return;
        (_leveled, _heightMap) = (true, kept.HeightMap);
        _session.Note("Recovery: the job found running is the one kept, it keeps its height map");
    }

    /// <summary>The program as it ran, put into the program cache once per program so a resume finds it later.</summary>
    private string? Md5Of(GCodeAnalysis program)
    {
        if (ReferenceEquals(program, _program)) return _md5;
        var content = Encoding.UTF8.GetBytes(string.Join('\n', program.Lines)); // the lines end with an empty one when the file ended with a line break
        try
        {
            _cache.Add(_tracker.File?.FileName ?? "program.nc", content);
            (_program, _md5) = (program, GCodeCache.Md5Of(content));
        }
        catch (IOException ex)
        {
            _session.Note($"Recovery: could not keep a copy of the program: {ex.Message}");
            (_program, _md5) = (program, null);
        }
        return _md5;
    }

    private JobSnapshot? Load()
    {
        try { return _repository.Get(_session.Address); }
        catch (SqliteException ex)
        {
            _session.Note($"Recovery: could not read where the last job stopped: {ex.Message}");
            return null;
        }
    }

    /// <summary>A snapshot that can't be written only costs the resume: the job goes on.</summary>
    private void Store(Action<JobSnapshotRepository> write)
    {
        try { write(_repository); }
        catch (SqliteException ex) { _session.Note($"Recovery: could not store where the job is: {ex.Message}"); }
    }
}

/// <summary>One <see cref="JobRecovery"/> per machine session, created with the session.</summary>
public sealed class JobRecoveries : IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<JobRecovery>> _recoveries = new(StringComparer.OrdinalIgnoreCase);
    private readonly JobTrackers _trackers;
    private readonly JobControls _controls;
    private readonly GCodeCache _cache;
    private readonly JobSnapshotRepository _repository;
    private readonly NotificationCenter _notifications;

    public JobRecoveries(MachineSessionManager sessions, JobTrackers trackers, JobControls controls, GCodeCache cache, JobSnapshotRepository repository,
        NotificationCenter notifications)
    {
        (_trackers, _controls, _cache, _repository, _notifications) = (trackers, controls, cache, repository, notifications);
        sessions.SessionCreated += s => Get(s);
    }

    // Lazy: a second instance would also watch the session.
    public JobRecovery Get(MachineSession session) => _recoveries.GetOrAdd(session.Address, _ => new Lazy<JobRecovery>(() =>
        new JobRecovery(session, _trackers.Get(session), _controls.Get(session), _cache, _repository, _notifications.Get(session)))).Value;

    public void Dispose()
    {
        foreach (var recovery in _recoveries.Values.Where(r => r.IsValueCreated)) recovery.Value.Dispose();
    }
}
