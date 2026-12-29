using System.Collections.Concurrent;
using TinkerCNC.Host.Notifications;
using TinkerCNC.Jobs;
using TinkerCNC.Programs;
using TinkerCNC.Queue;

namespace TinkerCNC.Host;

/// <summary>The queue can't do that right now.</summary>
public sealed class QueueException(Text text) : LocalizedException(text);

/// <summary>A queue entry as shown: with the names its ids stand for.</summary>
/// <param name="SetupName">Null for a job started from a file that is in no setup.</param>
public sealed record QueueItem(QueueEntry Entry, string? SetupName, string FileName, bool FileMissing)
{
    public string Label => SetupName is null ? FileName : $"{SetupName} · {FileName}";

    /// <summary>
    /// Why its last job failed, for people: as the queue raised it while the app runs, otherwise the English words
    /// stored with the entry (<see cref="QueueEntry.Error"/>).
    /// </summary>
    public Text? Error { get; init; } = Entry.Error is { } stored ? Text.Plain(stored) : null;
}

/// <summary>
/// The job queue of one machine: its entries (<see cref="QueueEntry"/>) run one after the other, each with the options
/// of its setup as they are when it starts, and each waiting for the go before anything moves (<see cref="JobGate"/>):
/// a press of the machine's button, or Resume here. A job started on the Job card is the queue's first entry, with the
/// options set there, and starts the queue (<see cref="StartJobAsync"/>): it runs at once, and more runs of it
/// (<see cref="SetRepeat"/>, also while it runs) and the entries after it follow. A failure (an alarm, Stop, a refused start, the
/// connection lost, a job that ended before its last operation) stops the queue with the entry marked failed; a
/// retry can begin at the tool operation that was interrupted (<see cref="JobControl.StartFrom"/>). The entries and
/// the copies queued for one run only live in the database and the queued files folder, so a queue survives a
/// restart of the app, stopped. Started while a job runs that the queue did not start (one started on the Job card or
/// elsewhere), the queue takes that job as its first one: it goes on once the job has finished, and stops when it fails.
/// </summary>
public sealed class JobQueue : IDisposable
{
    public const int MaxRepeat = 999;

    /// <summary>How long a stopped job may take to end: the machine drops its moves and says so in its next reports.</summary>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    private readonly MachineSession _session;
    private readonly JobControl _control;
    private readonly JobTracker _tracker;
    private readonly QueueRepository _repository;
    private readonly SetupLibrary _library;
    private readonly MachineNotifications _notifications;
    private readonly GCodeCache _cache;
    private readonly string _directory;
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<long, Text> _failures = new(); // why entries failed while the app runs
    private IReadOnlyList<QueueItem>? _items;
    private bool _wasPlaying;
    private bool _gateRaised;
    private bool _afterRunningJob;
    private DateTime _startedUtc;
    private (long Id, string? File)? _lost;  // the entry whose job ran when the connection dropped, and the file it played
    private string? _metAgain;               // the file of the job that was met again after that, until it ends

    public JobQueue(MachineSession session, JobControl control, JobTracker tracker, QueueRepository repository, SetupLibrary library,
        MachineNotifications notifications, GCodeCache cache, string directory)
    {
        _cache = cache;
        _session = session;
        _control = control;
        _tracker = tracker;
        _repository = repository;
        _library = library;
        _notifications = notifications;
        _directory = directory;
        Directory.CreateDirectory(directory);
        _session.Changed += OnSessionChanged;
        _library.Changed += Reload;
    }

    /// <summary>Raised after any change, from the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>Whether entries start one after the other right now.</summary>
    public bool Running { get; private set; }

    /// <summary>The entry whose job is on the machine or being started.</summary>
    public QueueEntry? Current { get; private set; }

    /// <summary>Why the queue stopped, until it is started or cleared again.</summary>
    public Text? Error { get; private set; }

    /// <summary>Every entry, done ones included, in queue order.</summary>
    public IReadOnlyList<QueueItem> Items => _items ??= Build();

    /// <summary>The entries still listed: everything but the done ones.</summary>
    public IReadOnlyList<QueueItem> Listed => Items.Where(i => i.Entry.State != QueueEntryState.Done).ToList();

    /// <summary>Runs that finished, over every entry.</summary>
    public int JobsDone => Items.Sum(i => i.Entry.Done);

    /// <summary>Runs in the queue altogether, finished ones included.</summary>
    public int JobsTotal => Items.Sum(i => i.Entry.Repeat);

    /// <summary>Whether the queue waits for a job it did not start to finish, and goes on after it.</summary>
    public bool AfterRunningJob => Running && Current is null && _afterRunningJob;

    /// <summary>Whether a queued job is held right after its start, waiting for the go.</summary>
    public bool WaitingForGo => Current is not null && JobGate.IsHeld(_session.Status) && _tracker.Preparing;

    /// <summary>
    /// Whether the queue, started now, begins only once a job that is on the machine has finished: one it did not start,
    /// or one of its own that it met again after the connection was gone.
    /// </summary>
    public bool StartsAfterRunningJob => !Running && (Current is not null || _session.Status?.IsPlaying == true);

    /// <summary>Why the queue can't be started right now, or null when it can.</summary>
    public Text? WhyNotStart =>
        Running ? HostTexts.Of("Queue.AlreadyRunning")
        : _session.State != SessionState.Connected ? HostTexts.Of("Machine.NotConnected")
        : !Items.Any(i => i.Entry.State == QueueEntryState.Pending) ? HostTexts.Of("Queue.NothingWaits")
        : !StartsAfterRunningJob && !JobControl.CanStartIn(_session.Status) ? HostTexts.Of("Queue.NotReady", MachineSession.StateOf(_session.Status))
        : null;

    /// <summary>Why there is nothing to stop, or null when the queue runs.</summary>
    public Text? WhyNotStop => Running ? null : HostTexts.Of("Queue.NotRunning");

    /// <summary>Why the go can't be given right now, or null when a job waits for it.</summary>
    public Text? WhyNotResume =>
        _session.State != SessionState.Connected ? HostTexts.Of("Machine.NotConnected")
        : !WaitingForGo ? HostTexts.Of("Queue.NotWaiting")
        : null;

    /// <summary>Why the queue can't be cleared right now, or null when it can: it has to be stopped, and hold something to take out.</summary>
    public Text? WhyNotClear =>
        Running ? HostTexts.Of("Queue.ClearRunning")
        : Items.Count == 0 ? HostTexts.Of("Queue.Empty")
        : Items.All(i => i.Entry.Id == Current?.Id) ? HostTexts.Of("Queue.EntryRunning")
        : null;

    /// <summary>The item whose job is on the machine.</summary>
    public QueueItem? CurrentItem => Current is { } current ? Items.FirstOrDefault(i => i.Entry.Id == current.Id) : null;

    /// <summary>Queues one of a setup's files.</summary>
    /// <exception cref="QueueException">The setup can't be queued (its work origin is the head position), or the file is
    /// deleted or missing.</exception>
    public QueueEntry AddSetupFile(long fileId, int repeat)
    {
        var file = _library.GetFile(fileId);
        var setup = Queueable(_library.Get(file.SetupId));
        if (file.IsDeleted) throw new QueueException(HostTexts.Of("Queue.FileDeleted", file.OriginalFileName));
        if (_library.PathOf(file) is var path && !File.Exists(path)) throw new QueueException(HostTexts.Of("Setup.FileMissing", file.OriginalFileName, path));
        return Insert(setup.Id, file.Id, null, null, null, repeat);
    }

    /// <summary>Queues a copy of a file for its runs only, with a setup's options.</summary>
    public QueueEntry AddCopy(long setupId, string fileName, byte[] content, int repeat)
    {
        var setup = Queueable(_library.Get(setupId));
        return InsertCopy(setup.Id, fileName, content, repeat);
    }

    /// <summary>
    /// Starts the job chosen on the Job card at once, as the queue's first entry, and the queue with it. It runs with the
    /// options as they are on the card and without waiting for the go (whoever pressed Start is at the machine); further
    /// runs of it (<see cref="SetRepeat"/>) and the entries after it follow, each waiting for the go. A start that fails
    /// leaves no entry behind; the Job card shows why (<see cref="JobControl.LastError"/>).
    /// </summary>
    /// <exception cref="QueueException">No program is chosen, or the machine can't start one right now.</exception>
    public async Task StartJobAsync()
    {
        if (_control.WhyNotStart is { } reason) throw new QueueException(reason);
        QueueEntry entry;
        QueueEntry? failed;
        lock (_lock)
        {
            if (Current is not null) throw new QueueException(HostTexts.Of("Job.Busy"));
            failed = FailedEntryOfCardJob();
            entry = failed ?? InsertCardJob();
            Current = entry;
            Running = true;
            Error = null;
            _gateRaised = false;
            _afterRunningJob = false;
            (_lost, _metAgain) = (null, null);
        }
        SetState(entry, QueueEntryState.Running, entry.Done, null, _control.StartSegment?.Index);
        _startedUtc = DateTime.UtcNow;
        _control.WaitForGo = false;
        await _control.StartAsync();
        if (_control.LastError is not null)
        {
            if (failed is null) Discard(entry);
            else FailAgain(failed);
            return;
        }
        lock (_lock) _wasPlaying = true;
        _session.Note($"Queue: {Label(entry)} started from the Job card (job {JobsDone + 1} of {JobsTotal}).");
    }

    /// <summary>Refuses an entry <see cref="Remove"/> would not take out, so nobody is asked about it first.</summary>
    public void EnsureCanRemove(long id) => NotDone(NotRunning(id));

    /// <summary>Takes an entry out; a queued copy's file goes with it. The running entry stays.</summary>
    public void Remove(long id)
    {
        var entry = NotDone(NotRunning(id));
        DeleteCopy(entry);
        _repository.Remove(id);
        Reload();
    }

    /// <summary>Moves a waiting entry up (negative) or down among the listed ones; past either end, nothing changes.</summary>
    /// <returns>Whether it moved.</returns>
    /// <exception cref="QueueException">The entry does not wait: it runs or failed.</exception>
    public bool Move(long id, int delta)
    {
        var place = PlaceOf(Movable(id)) + delta;
        return place >= 1 && place <= Listed.Count && MoveTo(id, place);
    }

    /// <summary>Moves a waiting entry to a place among the listed ones (1: the first); the others keep their order.</summary>
    /// <returns>Whether it moved: it may be there already.</returns>
    /// <exception cref="QueueException">There is no such place, or the entry does not wait: it runs or failed.</exception>
    public bool MoveTo(long id, int place)
    {
        var entry = Movable(id);
        var listed = Listed.Select(i => i.Entry).ToList();
        if (place < 1 || place > listed.Count) throw new QueueException(HostTexts.Of("Queue.NoSuchPlace", place, listed.Count));
        if (PlaceOf(entry) == place) return false;
        var order = listed.Where(e => e.Id != id).ToList();
        order.Insert(place - 1, entry);
        var last = int.MinValue;
        foreach (var (moved, position) in order.Zip(listed.Select(e => e.Position)))
        {
            last = Math.Max(position, last + 1); // the positions they had, in the new order; never two the same
            if (moved.Position != last) _repository.UpdatePosition(moved.Id, last);
        }
        Reload();
        return true;
    }

    /// <summary>Where an entry stands among the listed ones, counted from 1; 0 once it is no longer listed.</summary>
    public int PlaceOf(QueueEntry entry) => Listed.Select(i => i.Entry.Id).ToList().IndexOf(entry.Id) + 1;

    private QueueEntry Movable(long id) =>
        Get(id) is { State: QueueEntryState.Pending } entry ? entry : throw new QueueException(HostTexts.Of("Queue.OnlyWaitingMoved"));

    /// <summary>
    /// How often an entry runs, done runs included; also for the one on the machine, whose run counts (so it can't go
    /// below the runs done plus that one).
    /// </summary>
    /// <exception cref="QueueException">More runs of a job whose work origin is the head position (only the run started by
    /// hand can take it from there), or an entry that failed (it is retried first) or is done.</exception>
    public void SetRepeat(long id, int repeat)
    {
        var entry = NotDone(Get(id));
        if (entry.State == QueueEntryState.Failed) throw new QueueException(HostTexts.Of("Queue.RetryFirst"));
        var least = Math.Max(1, entry.Done + (entry.Id == Current?.Id ? 1 : 0));
        var wanted = Math.Clamp(repeat, least, MaxRepeat);
        if (wanted > least && entry.Options?.WorkOrigin == WorkOriginChoice.HeadPosition)
            throw new QueueException(HostTexts.Of("Queue.HeadPositionRepeat"));
        _repository.UpdateRepeat(entry.Id, wanted);
        lock (_lock)
        {
            if (Current?.Id == entry.Id) Current = Current with { Repeat = wanted };
        }
        Reload();
    }

    /// <summary>
    /// <see cref="Retry"/>, once it is known that the file has that operation. The one that was interrupted is one of
    /// the file's; so may be any of a file that can't be read, which the start then says.
    /// </summary>
    /// <exception cref="QueueException">The file has no such operation, or the entry has not failed.</exception>
    public async Task RetryAsync(long id, int? fromSegment)
    {
        var entry = Get(id);
        if (entry.State == QueueEntryState.Failed && fromSegment is { } from && from != 0 && from != entry.RestartSegment)
        {
            var operations = await OperationsOfAsync(id);
            if (from < 0 || (operations.Count > 0 && from >= operations.Count)) throw new QueueException(HostTexts.Of("Restart.NoSuchOperation"));
        }
        Retry(id, fromSegment);
    }

    /// <summary>A failed entry gets its next run, from the whole file or from a tool operation (its index).</summary>
    public void Retry(long id, int? fromSegment)
    {
        var entry = Get(id);
        if (entry.State != QueueEntryState.Failed) throw new QueueException(HostTexts.Of("Queue.OnlyFailedRetried"));
        _repository.UpdateState(id, QueueEntryState.Pending, entry.Done, null, fromSegment is > 0 ? fromSegment : null);
        Reload();
    }

    /// <summary>A queued copy becomes one of its setup's files, so it stays after the runs.</summary>
    public void KeepInSetup(long id)
    {
        var entry = NotDone(NotRunning(id));
        if (!entry.IsQueuedCopy) throw new QueueException(HostTexts.Of("Queue.AlreadyInSetup"));
        var setupId = entry.SetupId ?? throw new QueueException(HostTexts.Of("Queue.NoSetup"));
        var path = CopyPath(entry) ?? throw new QueueException(HostTexts.Of("Queue.CopyGone"));
        var file = _library.AddFile(setupId, entry.OriginalFileName ?? "program.nc", File.ReadAllBytes(path));
        _repository.UseSetupFile(id, file.Id);
        File.Delete(path);
        Reload();
    }

    /// <summary>Takes every entry out but the running one, done ones included, and forgets why the queue stopped.</summary>
    /// <exception cref="QueueException">The queue runs, or holds nothing to take out (<see cref="WhyNotClear"/>).</exception>
    public void Clear()
    {
        if (WhyNotClear is { } reason) throw new QueueException(reason);
        foreach (var item in Items.Where(i => i.Entry.Id != Current?.Id))
        {
            DeleteCopy(item.Entry);
            _repository.Remove(item.Entry.Id);
        }
        Error = null;
        Reload();
    }

    /// <summary>
    /// Starts the first pending entry and goes on from there; while the machine runs a job, the queue begins once that
    /// job has finished (<see cref="AfterRunningJob"/>).
    /// </summary>
    /// <exception cref="QueueException">The machine can't start a job right now, or no entry waits (<see cref="WhyNotStart"/>).</exception>
    public void Start()
    {
        bool afterRunningJob;
        lock (_lock)
        {
            if (Running) return;
            if (WhyNotStart is { } reason) throw new QueueException(reason);
            afterRunningJob = Current is null && _session.Status?.IsPlaying == true;
            Running = true;
            Error = null;
            _afterRunningJob = afterRunningJob;
            _wasPlaying = afterRunningJob;
            _startedUtc = DateTime.UtcNow;
        }
        Changed?.Invoke();
        if (afterRunningJob) _session.Note("Queue: starts once the running job has finished.");
        else _ = Task.Run(RunNextAsync);
    }

    /// <summary>
    /// Nothing further starts. A job the queue started is stopped too (its entry fails as "stopped"), and the machine
    /// is then reset, unlocked and homed (<see cref="MachineReset"/>), so nothing of that job is left in it. A job the
    /// queue only waits for goes on, and the machine is left alone; so is a machine that is taking a file.
    /// </summary>
    /// <exception cref="LocalizedException">The machine stayed locked after the reset: it was not homed.</exception>
    public async Task StopAsync()
    {
        bool own;
        lock (_lock)
        {
            own = Running && !_afterRunningJob;
            Running = false;
            _afterRunningJob = false;
        }
        Changed?.Invoke();
        if (!own || _session.State != SessionState.Connected || _session.Transferring) return;
        if (Current is not null && _session.Status?.IsPlaying == true)
        {
            await _control.StopAsync();
            await JobEndsAsync(); // its entry fails as stopped before the reset puts the machine into an alarm
        }
        await MachineReset.RunAsync(_session);
        _session.Note("Queue stopped: the machine was reset and unlocked, and is homing.");
    }

    /// <summary>Waits for the stopped job to end; a machine that does not say so in time is reset all the same.</summary>
    private async Task JobEndsAsync()
    {
        try { await _session.WaitForStatusAsync(status => !status.IsPlaying, StopTimeout); }
        catch (TimeoutException) { _session.Note("Queue: the machine did not report the end of the stopped job."); }
    }

    /// <summary>The go for a job that waits for it.</summary>
    /// <exception cref="QueueException">No job waits for the go (<see cref="WhyNotResume"/>).</exception>
    public Task ResumeAsync() => WhyNotResume is { } reason ? throw new QueueException(reason) : _control.ContinueAsync();

    /// <summary>
    /// The tool operations of an entry's file, for a retry that begins at one of them; none when the entry or its file
    /// is gone. Reading and analysing a large file takes seconds, so it runs off the caller's thread, once per file.
    /// </summary>
    public Task<IReadOnlyList<GCode.ToolSegment>> OperationsOfAsync(long id) => Task.Run(() => OperationsOf(id));

    private IReadOnlyList<GCode.ToolSegment> OperationsOf(long id) =>
        Find(id) is { } entry && AnalysisOf(entry) is { } program ? program.Segments : [];

    /// <summary>The entry's file, analysed (once per file); null when it is gone.</summary>
    private GCode.GCodeAnalysis? AnalysisOf(QueueEntry entry)
    {
        try
        {
            var content = entry.FileId is { } fileId ? _library.ReadFile(_library.GetFile(fileId))
                : CopyPath(entry) is { } path ? File.ReadAllBytes(path) : null;
            return content is null ? null : _cache.AnalysisOf(content);
        }
        catch (Exception ex) when (ex is SetupException or QueueException or IOException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        _library.Changed -= Reload;
    }

    private async Task RunNextAsync()
    {
        QueueEntry? entry;
        lock (_lock)
        {
            if (!Running || Current is not null) return;
            entry = NextPending();
            if (entry is null)
            {
                Running = false;
                _session.Note("Queue finished.");
                _notifications.Raise(new MessageNotification(HostTexts.Of("Queue.Finished.Title"), HostTexts.Of("Queue.Finished.Message", JobsDone),
                    "info", "check"));
                Changed?.Invoke();
                return;
            }
            Current = entry;
            _gateRaised = false;
            _afterRunningJob = false;
            (_lost, _metAgain) = (null, null);
        }
        SetState(entry, QueueEntryState.Running, entry.Done, null, entry.RestartSegment);
        try
        {
            var (setup, file, name, content, options) = Resolve(entry);
            _control.LoadQueued(setup, file, name, content, options, entry.RestartSegment);
            _control.WaitForGo = true;
            _startedUtc = DateTime.UtcNow;
            await _control.StartAsync();
            if (_control.LastError is { } error)
            {
                Fail(entry, error);
                return;
            }
            lock (_lock) _wasPlaying = true;
            _session.Note($"Queue: {Label(entry)} started (job {JobsDone + 1} of {JobsTotal}).");
        }
        catch (Exception ex) when (ex is SetupException or QueueException or InvalidOperationException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Fail(entry, Text.Of(ex));
        }
        finally
        {
            _control.WaitForGo = false;
        }
    }

    /// <summary>The first listed entry with runs left; entries with none are marked done on the way.</summary>
    private QueueEntry? NextPending()
    {
        foreach (var entry in Items.Select(i => i.Entry).Where(e => e.State == QueueEntryState.Pending))
        {
            if (entry.Remaining > 0) return entry;
            DeleteCopy(entry);
            SetState(entry, QueueEntryState.Done, entry.Done, null, null);
        }
        return null;
    }

    private void OnSessionChanged()
    {
        QueueEntry? ended = null;
        (long Id, string? File)? metAgain = null;
        var awaitedJobEnded = false;
        lock (_lock)
        {
            var connected = _session.State == SessionState.Connected;
            var playing = connected && _session.Status?.IsPlaying == true;
            var wasPlaying = _wasPlaying;
            _wasPlaying = playing;
            if (Current is not { } current)
            {
                metAgain = LostJobMetAgain(connected, playing);
                if (metAgain is null && !Running) return;
                if (metAgain is null && !connected)
                {
                    Running = false;
                    _afterRunningJob = false;
                    Error = HostTexts.Of("Queue.ConnectionLost");
                }
                else if (metAgain is null && _afterRunningJob && wasPlaying && !playing)
                {
                    awaitedJobEnded = true;
                }
                else if (metAgain is null)
                {
                    return;
                }
            }
            else if (wasPlaying && !playing)
            {
                ended = current;
                _lost = connected ? null : (current.Id, _tracker.File?.FileName);
            }
            else if (WaitingForGo && !_gateRaised)
            {
                _gateRaised = true;
                _notifications.Raise(new QueueGateNotification(HostTexts.Of("Queue.GateJob", Label(current), JobsDone + 1, JobsTotal)));
            }
            else
            {
                return;
            }
        }
        if (ended is { } entry)
        {
            if ((EndReason() ?? NotTheJobMetAgain()) is { } reason) Fail(entry, reason);
            else Succeed(entry);
        }
        if (metAgain is { } lost) GoOnWith(lost.Id, lost.File);
        if (awaitedJobEnded) GoOnAfterRunningJob();
        Changed?.Invoke();
    }

    /// <summary>
    /// The machine reports again after the connection dropped in the middle of an entry's job (caller holds the
    /// lock): the entry, when the machine still plays; nothing when it does not, or says nothing yet.
    /// </summary>
    private (long Id, string? File)? LostJobMetAgain(bool connected, bool playing)
    {
        if (_lost is not { } lost || !connected || _session.Status is null) return null;
        _lost = null;
        return playing ? lost : null;
    }

    /// <summary>
    /// The machine went on with an entry's job while the connection was gone: the entry is the one on the machine
    /// again (not failed, with a retry that would cut the piece a second time), and how the job ends decides about
    /// it as usual. The queue stays stopped; started again, it goes on after this job.
    /// </summary>
    private void GoOnWith(long id, string? file)
    {
        if (_repository.Get(id) is not { State: QueueEntryState.Failed or QueueEntryState.Pending } entry) return; // removed meanwhile
        lock (_lock)
        {
            if (Current is not null) return;
            Current = entry;
            Error = null;
            _gateRaised = true; // it is past its go
            _metAgain = file;
        }
        SetState(entry, QueueEntryState.Running, entry.Done, null, _control.StartSegment?.Index);
        _session.Note($"Queue: the machine went on with {Label(entry)} while the connection was gone; it counts once it has finished.");
    }

    /// <summary>
    /// A job met again after the connection dropped counts for its entry only when it is the file the entry played:
    /// the machine may have been started on another one meanwhile.
    /// </summary>
    private Text? NotTheJobMetAgain()
    {
        var expected = Interlocked.Exchange(ref _metAgain, null);
        return expected is null || string.Equals(_tracker.LastRun?.FileName, expected, StringComparison.OrdinalIgnoreCase)
            ? null
            : HostTexts.Of("Queue.ConnectionLost");
    }

    /// <summary>The job the queue waited for has ended: the queue begins, or stops when that job did not finish.</summary>
    private void GoOnAfterRunningJob()
    {
        var reason = EndReason();
        lock (_lock)
        {
            _afterRunningJob = false;
            if (reason is not null)
            {
                Running = false;
                Error = HostTexts.Of("Queue.BeforeFailed", reason);
            }
        }
        if (reason is null)
        {
            _ = Task.Run(RunNextAsync); // off the session's thread: the start sends commands and waits
            return;
        }
        _session.Note($"Queue stopped: the job before it did not finish: {reason}");
        _notifications.Raise(new MessageNotification(HostTexts.Of("Queue.Stopped.Title"), HostTexts.Of("Queue.BeforeFailed.Message", reason),
            "alarm", "alert"));
    }

    /// <summary>Why the job that just ended did not finish, or null when it did.</summary>
    private Text? EndReason()
    {
        if (_session.State != SessionState.Connected) return HostTexts.Of("Queue.ConnectionLost");
        if (JobSuspension.HasState(_session.Status, "Alarm"))
            return HostTexts.Of("Queue.Alarm", _session.AlarmText);
        if (_control.StopRequestedUtc > _startedUtc) return HostTexts.Of("Queue.Stopped");
        if (_tracker.LastRun is { EndedEarly: true } run && run.EndedUtc >= _startedUtc)
            return run.Interrupted is { } at ? HostTexts.Of("Queue.EndedEarlyAt", at.DisplayLabel) : HostTexts.Of("Queue.EndedEarly");
        return null;
    }

    private void Succeed(QueueEntry ended)
    {
        var entry = _repository.Get(ended.Id) ?? ended; // its repeat count may have changed while it ran
        var done = entry.Done + 1;
        var finished = done >= entry.Repeat;
        if (finished) DeleteCopy(entry);
        SetState(entry, finished ? QueueEntryState.Done : QueueEntryState.Pending, done, null, null);
        _session.Note($"Queue: {Label(entry)} finished ({done} of {entry.Repeat}).");
        lock (_lock) Current = null;
        Reload();
        _ = Task.Run(RunNextAsync); // off the session's thread: the next start sends commands and waits
    }

    /// <summary>The entry failed: the reason is stored in English with it and kept as a text for the dashboards.</summary>
    private void Fail(QueueEntry entry, Text reason)
    {
        var interrupted = _tracker.LastRun is { EndedEarly: true, EndedUtc: var at } run && at >= _startedUtc ? run.Interrupted?.Index : null;
        _failures[entry.Id] = reason;
        SetState(entry, QueueEntryState.Failed, entry.Done, reason.ToString(), interrupted is > 0 ? interrupted : null);
        var label = Label(entry);
        lock (_lock)
        {
            Current = null;
            Running = false;
            Error = HostTexts.Of("Queue.EntryFailed", label, reason);
        }
        _session.Note($"Queue stopped: {label}: {reason}");
        _notifications.Raise(new MessageNotification(HostTexts.Of("Queue.Stopped.Title"), HostTexts.Of("Queue.EntryFailed.Message", label, reason),
            "alarm", "alert"));
        Reload();
    }

    /// <summary>What a run of the entry needs: its setup (if any), file, and the options it runs with.</summary>
    private (Setup? Setup, SetupFile? File, string Name, byte[] Content, JobStartOptions Options) Resolve(QueueEntry entry)
    {
        var (setup, options) = SetupAndOptions(entry);
        if (entry.FileId is { } fileId)
        {
            var file = _library.FindFile(fileId);
            if (file is null || file.IsDeleted) throw new QueueException(HostTexts.Of("Queue.FileGone"));
            return (setup, file, file.OriginalFileName, _library.ReadFile(file), options);
        }
        var path = CopyPath(entry) ?? throw new QueueException(HostTexts.Of("Queue.CopyMissing"));
        return (setup, null, entry.OriginalFileName ?? "program.nc", File.ReadAllBytes(path), options);
    }

    /// <summary>
    /// The entry's own options (a job from the Job card; its setup, if still there, only names it), or its setup's as
    /// they are now. A later run can't set the work origin at the head position: nobody placed the head for it.
    /// </summary>
    private (Setup? Setup, JobStartOptions Options) SetupAndOptions(QueueEntry entry)
    {
        var setup = entry.SetupId is { } setupId ? _library.Find(setupId) : null;
        if (entry.Options is not { } own)
        {
            var queueable = Queueable(setup ?? throw new QueueException(HostTexts.Of("Queue.SetupGone")));
            return (queueable, queueable.Options);
        }
        if (own.WorkOrigin == WorkOriginChoice.HeadPosition) throw new QueueException(HostTexts.Of("Queue.HeadPositionRepeat"));
        return (setup is { IsDeleted: false } ? setup : null, own);
    }

    private static Setup Queueable(Setup setup)
    {
        if (setup.IsDeleted) throw new QueueException(HostTexts.Of("Setup.Deleted", setup.Name));
        if (setup.Options.WorkOrigin == WorkOriginChoice.HeadPosition) throw new QueueException(HostTexts.Of("Queue.HeadPositionOrigin", setup.Name));
        return setup;
    }

    /// <summary>
    /// The failed entry the Job card's job goes on with: a resume, or a start from a later tool, of that entry's file
    /// finishes the piece the entry failed at. It is that entry's run then, not a job of its own beside an entry that
    /// still offers a retry.
    /// </summary>
    private QueueEntry? FailedEntryOfCardJob()
    {
        if ((_control.Resuming is null && _control.StartSegment is null) || _control.WholeProgram is not { } program) return null;
        return Items.Select(i => i.Entry)
            .FirstOrDefault(e => e.State == QueueEntryState.Failed && AnalysisOf(e)?.HasLinesOf(program.Analysis) == true);
    }

    /// <summary>The start from the Job card failed: the entry it went on with is failed as before, and the queue stops again.</summary>
    private void FailAgain(QueueEntry failed)
    {
        lock (_lock)
        {
            Current = null;
            Running = false;
        }
        _repository.UpdateState(failed.Id, QueueEntryState.Failed, failed.Done, failed.Error, failed.RestartSegment);
        Reload();
    }

    /// <summary>
    /// The Job card's program as an entry before every other: its setup's file, or a copy of the whole file. The
    /// entry keeps the options of a whole run: a start from a later tool switches probing off for that one run only
    /// (it is loaded as a restart again when retried from a tool), and further runs are whole files.
    /// </summary>
    private QueueEntry InsertCardJob()
    {
        var program = _control.WholeProgram ?? throw new QueueException(HostTexts.Of("Program.ChooseFirst"));
        var (setup, file, options) = (_control.Setup, _control.SetupFile, _control.WholeRunOptions.Clone());
        var first = Items.Count == 0 ? 1 : Items.Min(i => i.Entry.Position) - 1;
        return file is not null && file.SetupId == setup?.Id
            ? Insert(setup.Id, file.Id, null, null, null, 1, options, first)
            : InsertCopy(setup?.Id, program.Source.FileName, program.Content, 1, options, first);
    }

    private QueueEntry InsertCopy(long? setupId, string fileName, byte[] content, int repeat, JobStartOptions? options = null, int? position = null)
    {
        var stored = StoredFiles.Store(_directory, fileName, content);
        try
        {
            return Insert(setupId, null, stored, StoredFiles.FileNameOf(fileName), GCodeCache.Md5Of(content), repeat, options, position);
        }
        catch
        {
            File.Delete(Path.Combine(_directory, stored));
            throw;
        }
    }

    /// <param name="position">Where it goes; null: after every other entry.</param>
    private QueueEntry Insert(long? setupId, long? fileId, string? stored, string? originalFileName, string? md5, int repeat,
        JobStartOptions? options = null, int? position = null)
    {
        var at = position ?? (Items.Count == 0 ? 1 : Items.Max(i => i.Entry.Position) + 1);
        var id = _repository.Insert(_session.Address, at, setupId, fileId, stored, originalFileName, md5, Math.Clamp(repeat, 1, MaxRepeat),
            DateTime.UtcNow, options);
        Reload();
        return Get(id);
    }

    /// <summary>A job from the Job card that never ran: it goes as if it had not been queued, and the queue stops again.</summary>
    private void Discard(QueueEntry entry)
    {
        lock (_lock)
        {
            Current = null;
            Running = false;
        }
        DeleteCopy(entry);
        _repository.Remove(entry.Id);
        Reload();
    }

    private void SetState(QueueEntry entry, QueueEntryState state, int done, string? error, int? restartSegment)
    {
        if (error is null) _failures.TryRemove(entry.Id, out _);
        _repository.UpdateState(entry.Id, state, done, error, restartSegment);
        Reload();
    }

    private QueueEntry Get(long id) => Find(id) ?? throw new QueueException(HostTexts.Of("Queue.EntryGone"));

    /// <summary>
    /// An entry of this machine; null when there is none with that id. The ids count over all machines, and another
    /// machine's entry is not this queue's to change: whether its job runs is known only there.
    /// </summary>
    private QueueEntry? Find(long id) =>
        _repository.Get(id) is { } entry && string.Equals(entry.Machine, _session.Address, StringComparison.OrdinalIgnoreCase) ? entry : null;

    private QueueEntry NotRunning(long id)
    {
        var entry = Get(id);
        return entry.Id == Current?.Id ? throw new QueueException(HostTexts.Of("Queue.EntryRunning")) : entry;
    }

    private static QueueEntry NotDone(QueueEntry entry) =>
        entry.State == QueueEntryState.Done ? throw new QueueException(HostTexts.Of("Queue.EntryDone")) : entry;

    private string? CopyPath(QueueEntry entry) =>
        entry.StoredFile is { } stored && Path.Combine(_directory, stored) is { } path && File.Exists(path) ? path : null;

    private void DeleteCopy(QueueEntry entry)
    {
        if (CopyPath(entry) is { } path) File.Delete(path);
        if (entry.StoredFile is not null) _repository.ClearStoredFile(entry.Id);
    }

    /// <summary>The entry for people: setup and file, or what is known of it.</summary>
    private Text Label(QueueEntry entry) =>
        (Items.FirstOrDefault(i => i.Entry.Id == entry.Id)?.Label ?? entry.OriginalFileName) is { } label ? Text.Plain(label) : HostTexts.Of("Queue.Job");

    private IReadOnlyList<QueueItem> Build()
    {
        var setups = _library.List(includeDeleted: true);
        var names = setups.ToDictionary(e => e.Setup.Id, e => e.Setup.Name);
        var files = setups.SelectMany(e => e.Files).ToDictionary(f => f.File.Id);
        return _repository.List(_session.Address).Select(e => WithFailure(ItemOf(e, names, files))).ToList();
    }

    private QueueItem ItemOf(QueueEntry e, Dictionary<long, string> names, Dictionary<long, SetupFileEntry> files)
    {
        var setupName = e.SetupId is { } setupId ? names.GetValueOrDefault(setupId, "?") : null;
        if (e.FileId is { } fileId && files.TryGetValue(fileId, out var file))
            return new QueueItem(e, setupName, file.File.OriginalFileName, file.FileMissing || file.File.IsDeleted);
        return new QueueItem(e, setupName, e.OriginalFileName ?? "?", e.FileId is not null || CopyPath(e) is null);
    }

    private QueueItem WithFailure(QueueItem item) =>
        item.Entry.Error is not null && _failures.TryGetValue(item.Entry.Id, out var reason) ? item with { Error = reason } : item;

    /// <summary>Lists again on the next read: the entries or the names changed.</summary>
    private void Reload()
    {
        _items = null;
        Changed?.Invoke();
    }
}

/// <summary>One <see cref="JobQueue"/> per machine session, kept while the app runs.</summary>
public sealed class JobQueues(JobControls controls, JobTrackers trackers, QueueRepository repository, SetupLibrary library,
    NotificationCenter notifications, GCodeCache cache, AppPaths paths)
{
    private readonly ConcurrentDictionary<string, JobQueue> _queues = new(StringComparer.OrdinalIgnoreCase);

    public JobQueue Get(MachineSession session) => _queues.GetOrAdd(session.Address, _ =>
        new JobQueue(session, controls.Get(session), trackers.Get(session), repository, library, notifications.Get(session), cache, paths.QueuedFiles));
}
