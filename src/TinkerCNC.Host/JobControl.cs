using System.Collections.Concurrent;
using TinkerCNC.GCode;
using TinkerCNC.Jobs;
using TinkerCNC.Programs;
using TinkerCNC.Transfer;

namespace TinkerCNC.Host;

/// <summary>Where a program to start comes from.</summary>
public interface IProgramSource
{
    string FileName { get; }

    /// <summary>Where the program is run from on the machine's SD card.</summary>
    string MachinePath { get; }

    /// <summary>Whether starting it transfers the file to the machine first.</summary>
    bool NeedsUpload { get; }

    /// <summary>Where it is and how it gets to the machine, for people.</summary>
    Text Describe();

    /// <summary>Makes sure the program is on the machine's SD card.</summary>
    Task PutOnMachineAsync(MachineSession session, IProgress<UploadProgress> progress);
}

/// <summary>A file kept here (from this computer, a setup or the queue): uploaded to the programs folder before it starts.</summary>
/// <param name="Origin">Where it comes from, for <see cref="Describe"/>; null: from this computer.</param>
public sealed record LocalProgram(string FileName, byte[] Content, Text? Origin = null) : IProgramSource
{
    public string MachinePath => RemotePath.ForProgram(FileName);

    public bool NeedsUpload => true;

    public Text Describe() => HostTexts.Of("Program.Local", Origin ?? HostTexts.Of("Program.FromComputer"), MachinePath);

    public Task PutOnMachineAsync(MachineSession session, IProgress<UploadProgress> progress) =>
        session.UploadAsync(MachinePath, Content, progress);
}

/// <summary>A file already on the machine.</summary>
public sealed record MachineProgram(string MachinePath) : IProgramSource
{
    public string FileName => RemotePath.FileName(MachinePath);

    public bool NeedsUpload => false;

    public Text Describe() => HostTexts.Of("Program.OnMachine", MachinePath);

    public Task PutOnMachineAsync(MachineSession session, IProgress<UploadProgress> progress) => Task.CompletedTask;
}

/// <summary>The program chosen to run, with its content and analysis.</summary>
public sealed record SelectedProgram(IProgramSource Source, byte[] Content, GCodeAnalysis Analysis)
{
    /// <summary>The extent of its cutting moves in work coordinates; null when it has none.</summary>
    public ToolpathBounds? Bounds { get; } = Analysis.Toolpath.CutBounds();

    /// <summary>Whether it changes to a tool of its own.</summary>
    public bool SelectsTool { get; } = Analysis.Segments.Any(s => s.ToolNumber is not null);

    /// <summary>The work offset it cuts in (<see cref="GCodeAnalysis.CuttingWorkOffset"/>).</summary>
    public int WorkOffset { get; } = Analysis.CuttingWorkOffset;
}

public enum JobControlPhase { None, Loading, Uploading, Starting }

/// <summary>
/// Starts, pauses and stops programs on one machine. A program is chosen from this computer or from the machine's
/// programs folder (<see cref="RemotePath.GCodeDirectory"/>); starting it uploads it if needed and sends the commands
/// of a <see cref="JobStartPlan"/> built from <see cref="Options"/>, which are saved per machine. Once the machine
/// plays it, the <see cref="JobTracker"/> follows it as any other job.
/// </summary>
public sealed partial class JobControl
{
    /// <summary>Longest wait for the machine to report the program playing after <c>play</c>.</summary>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Longest wait for the machine to report the feed hold of the gate (<see cref="JobGate"/>).</summary>
    private static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(5);

    private readonly MachineSession _session;
    private readonly JobTracker _tracker;
    private readonly GCodeCache _cache;
    private readonly JobOptionsStore _store;
    private readonly SetupLibrary _library;
    private readonly IReadOnlyList<(Func<JobControl, bool> Blocks, Func<JobControl, Text> Reason)> _startRules;
    private int _busy;
    private long? _optionsSetupId;          // the setup the options set here came from; null: the machine's own
    private long? _optionsFileId;           // that setup's file the program was
    private GCodeAnalysis? _optionsProgram; // the program they were last chosen for

    public JobControl(MachineSession session, JobTracker tracker, GCodeCache cache, JobOptionsStore store, SetupLibrary library,
        CameraService camera)
    {
        _library = library;
        _library.Changed += OnLibraryChanged;
        _session = session;
        _tracker = tracker;
        _cache = cache;
        _store = store;
        Timelapse = new JobTimelapse(session, camera);
        Options = store.Get(session.Address);
        _startRules =
        [
            (c => c._session.State != SessionState.Connected, _ => HostTexts.Of("Machine.NotConnected")),
            (c => c.Program is null, _ => HostTexts.Of("Program.ChooseFirst")),
            (c => c.IsBusy, _ => HostTexts.Of("Job.Busy")),
            (c => c._session.Limits.Travel is null, c => c._session.Limits.Error ?? HostTexts.Of("Limits.Unknown")),
            (c => c._session.BedCleaning.IsRunning, _ => HostTexts.Of("Start.BedCleaning")),
            (c => c._session.Transferring, _ => HostTexts.Of("Start.Transferring")),
            (c => !CanStartIn(c._session.Status), c => HostTexts.Of("Start.NotIdle", MachineSession.StateOf(c._session.Status))),
        ];
    }

    /// <summary>The address of the machine it runs programs on.</summary>
    public string Machine => _session.Address;

    /// <summary>
    /// The options the next start uses; <see cref="ChangeOptions"/> changes them. Loading a setup's file replaces them.
    /// </summary>
    public JobStartOptions Options { get; private set; }

    /// <summary>The time-lapse of the job started here, when <see cref="JobStartOptions.Timelapse"/> was on.</summary>
    public JobTimelapse Timelapse { get; }

    /// <summary>
    /// Wait for the go before anything moves (<see cref="JobGate"/>): the machine's button or <see cref="ContinueAsync"/>
    /// lets the job go on; set by the queue for its jobs.
    /// </summary>
    public bool WaitForGo { get; set; }

    /// <summary>When Stop was last requested here, so a job that was stopped can be told from one that finished.</summary>
    public DateTime? StopRequestedUtc { get; private set; }

    public SelectedProgram? Program { get; private set; }
    public JobControlPhase Phase { get; private set; }
    public bool IsBusy => Phase != JobControlPhase.None;
    public UploadProgress? Upload { get; private set; }
    public DownloadProgress? Download { get; private set; }

    /// <summary>The file being read and analysed while <see cref="Phase"/> is <see cref="JobControlPhase.Loading"/>.</summary>
    public string? LoadingFileName { get; private set; }

    /// <summary>Why the last request failed, or null.</summary>
    public Text? LastError { get; private set; }

    /// <summary>The programs folder on the machine, as last listed.</summary>
    public IReadOnlyList<RemoteEntry>? MachineFiles { get; private set; }
    public bool ListingFiles { get; private set; }

    /// <summary>Job options this machine offers; empty while its type (travel) is unknown.</summary>
    public IReadOnlyList<JobMode> Modes => _session.Limits.Travel is { } travel ? MachineTypes.JobModesFor(travel) : [];

    public static bool CanStartIn(StatusReport? status) => MachineSession.IsIdle(status) && status?.IsPlaying != true;

    /// <summary>Why a program can't be started right now, or null when it can.</summary>
    public Text? WhyNotStart => _startRules.FirstOrDefault(r => r.Blocks(this)) is { Reason: { } reason } ? reason(this) : null;

    public bool CanPause => _session.LiveStatus is { IsPlaying: true } status && JobSuspension.HasState(status, "Run");
    public bool CanResume => _session.LiveStatus is { } status && (JobSuspension.IsSuspended(status) || JobGate.IsHeld(status)) && !_session.BedCleaning.IsRunning;
    public bool CanStop => _session.LiveStatus?.IsPlaying == true && !_session.BedCleaning.IsRunning;

    /// <summary>Why the running program can't be paused right now, or null when it can.</summary>
    public Text? WhyNotPause => CanPause ? null : WhyNotRunning ?? HostTexts.Of("Pause.NotCutting", MachineSession.StateOf(_session.LiveStatus));

    /// <summary>Why nothing can be resumed right now, or null when it can.</summary>
    public Text? WhyNotResume => CanResume ? null
        : _session.BedCleaning.IsRunning ? HostTexts.Of("Start.BedCleaning")
        : HostTexts.Of("Pause.NothingToResume", MachineSession.StateOf(_session.LiveStatus));

    /// <summary>Why the running program can't be stopped right now, or null when it can.</summary>
    public Text? WhyNotStop => CanStop ? null : WhyNotRunning ?? HostTexts.Of("Start.BedCleaning");

    /// <summary>Why there is no running program to do something with, or null when one runs.</summary>
    public Text? WhyNotRunning => _tracker.IsPlaying ? null : HostTexts.Of("Job.NoneRunning");

    /// <summary>
    /// Why the chosen program and its options are left alone right now, or null when they can be changed: something
    /// is being loaded or started, or a job runs (the Job card shows that job then, and offers none of it).
    /// </summary>
    public Text? WhyNotPrepare => IsBusy ? HostTexts.Of("Job.Busy") : _tracker.IsPlaying ? HostTexts.Of("Job.Running") : null;

    /// <exception cref="LocalizedException"><see cref="WhyNotPrepare"/>.</exception>
    public void RequirePreparing()
    {
        if (WhyNotPrepare is { } reason) throw new LocalizedException(reason);
    }

    /// <summary>
    /// Changes the options the next start uses: all that is asked for, or nothing when a part of it is refused. They
    /// are remembered for the machine when a program is started with them (<see cref="StartAsync"/>), as before.
    /// </summary>
    /// <param name="write">Writes the new values; the two that come beside it are set before it.</param>
    /// <param name="zProbe">Switches the auto Z probe; switched on, it probes in the middle of the program's area.</param>
    /// <param name="zProbeFromWorkOrigin">Changes what the Z probe offset counts from, keeping the point.</param>
    /// <param name="zProbePointGiven">The point is among the new values: switching the probe on doesn't move it.</param>
    /// <param name="withinLimits">
    /// Refuses a new value outside its limits (<see cref="JobOptionLimits"/>). Without it such a value is taken, as a
    /// field of the dashboard takes what is typed: the field says so, and the start is refused (<see cref="Plan"/>).
    /// </param>
    /// <exception cref="LocalizedException">Something is being started, a job runs, or a value can't be taken.</exception>
    public void ChangeOptions(
        Action<JobStartOptions> write, bool? zProbe = null, bool? zProbeFromWorkOrigin = null, bool zProbePointGiven = false, bool withinLimits = false)
    {
        RequirePreparing();
        var changed = Options.Clone();
        if (zProbe == true && !changed.ZProbe && !zProbePointGiven && Program?.Bounds is { } bounds) changed.ZProbeAtCenterOf(bounds);
        changed.ZProbe = zProbe ?? changed.ZProbe;
        if (zProbeFromWorkOrigin is { } fromWorkOrigin) changed.SetZProbeFromWorkOrigin(fromWorkOrigin, Program?.Bounds);
        write(changed);
        JobOptionLimits.Require(changed, Options, withinLimits);
        Options = changed;
        _session.NotifyChanged();
    }

    /// <summary>Forgets the chosen program; the next start needs a new choice. Nothing changes while a job runs.</summary>
    public void Clear()
    {
        if (IsBusy) throw new LocalizedException(HostTexts.Of("Job.Busy"));
        Program = null;
        Setup = null;
        SetupFile = null;
        ForgetRestart();
        LastError = null;
        _tracker.ClearProgram();
        _session.NotifyChanged();
    }

    /// <summary>Chooses a file from this computer.</summary>
    public Task LoadLocalAsync(string fileName, byte[] content)
    {
        var name = ProgramFile.NameOf(fileName);
        return ChooseAsync(name, () => Use(new LocalProgram(name, content), content, _cache.Add(name, content), setup: null, file: null));
    }

    /// <summary>Chooses a file on the machine; it is downloaded (or taken from the cache) to analyse it.</summary>
    /// <exception cref="LocalizedException">It is no path in the programs folder, or a job runs (<see cref="RequireFilesReachable"/>).</exception>
    public async Task LoadFromMachineAsync(string machinePath)
    {
        RequireFilesReachable();
        if (!RemotePath.IsProgram(machinePath)) throw new LocalizedException(HostTexts.Of("Program.NotInFolder", RemotePath.GCodeDirectory));
        var name = RemotePath.FileName(machinePath);
        await RunExclusiveAsync(JobControlPhase.Loading, async () =>
        {
            LoadingFileName = name;
            var progress = new Progress<DownloadProgress>(p => { Download = p; _session.NotifyChanged(); });
            var result = await _session.DownloadAsync(machinePath, progress, _cache);
            Download = null;
            _session.NotifyChanged();
            await Task.Run(() => Use(new MachineProgram(machinePath), result.Content, _cache.Add(name, result.Content), setup: null, file: null));
        });
        Download = null;
        LoadingFileName = null;
    }

    /// <summary>Lists the machine's programs folder, newest first.</summary>
    /// <exception cref="LocalizedException">A job runs (<see cref="RequireFilesReachable"/>).</exception>
    public async Task RefreshFilesAsync()
    {
        RequireFilesReachable();
        ListingFiles = true;
        _session.NotifyChanged();
        try
        {
            var entries = await _session.ListFilesAsync(RemotePath.GCodeDirectory);
            MachineFiles = entries.Where(e => !e.IsDirectory).OrderByDescending(e => e.Modified).ThenBy(e => e.Name).ToList();
        }
        finally
        {
            ListingFiles = false;
            _session.NotifyChanged();
        }
    }

    /// <summary>
    /// While a job runs, nothing is read from the machine's storage by hand: the machine takes no command during a
    /// transfer, so a hold or a stop would have to wait for it.
    /// </summary>
    private void RequireFilesReachable()
    {
        if (_tracker.IsPlaying) throw new LocalizedException(HostTexts.Of("Program.FilesWhileRunning"));
        _session.EnsureHeadIsFree(); // a bed cleaning sends its moves one by one: a transfer would cut it off halfway
    }

    /// <summary>The commands a start would send now.</summary>
    /// <exception cref="JobStartException">The options don't fit the program or the machine.</exception>
    public JobStartPlan Plan()
    {
        var program = Program ?? throw new JobStartException(HostTexts.Of("Program.ChooseFirst"));
        var travel = _session.Limits.Travel ?? throw new JobStartException(HostTexts.Of("Limits.Unknown"));
        var status = _session.Status;
        var context = new JobStartContext(
            travel, program.Bounds, status?.MachinePosition, status?.Tool?.Active, Modes, program.SelectsTool, program.WorkOffset);
        return JobStartPlan.Create(Options, context, program.Source.MachinePath, WaitForGo);
    }

    /// <summary>Uploads the program if needed and starts it; a failure ends up in <see cref="LastError"/>.</summary>
    public async Task StartAsync()
    {
        if (WhyNotStart is { } reason)
        {
            LastError = reason;
            _session.NotifyChanged();
            return;
        }
        var program = Program!;
        var (setup, file) = (Setup, SetupFile);
        await RunExclusiveAsync(JobControlPhase.Uploading, async () =>
        {
            var plan = Plan();
            _store.Save(_session.Address, WholeRunOptions); // a restart's probing-off is not what the machine is set up with
            await SwitchMachineMapOffAsync();
            var progress = new Progress<UploadProgress>(p => { Upload = p; _session.NotifyChanged(); });
            await program.Source.PutOnMachineAsync(_session, progress);
            SetPhase(JobControlPhase.Starting);
            await RunAsync(plan, program);
            if (Options.Timelapse) Timelapse.Begin(program.Source.FileName);
            if (setup is not null) CountStart(setup, file);
        });
        Upload = null;
    }

    /// <summary>Switches the auto Z probe; switched on, it probes in the middle of the program's area.</summary>
    public void SetZProbe(bool on) => ChangeOptions(_ => { }, zProbe: on);

    /// <summary>Puts the Z probing point in the middle of the program's area, counted from its corner.</summary>
    /// <exception cref="LocalizedException">No program that cuts something is chosen, or see <see cref="ChangeOptions"/>.</exception>
    public void CenterZProbe()
    {
        var bounds = (Program ?? throw new LocalizedException(HostTexts.Of("Program.ChooseFirst"))).Bounds;
        ChangeOptions(options => { if (bounds is not null) options.ZProbeAtCenterOf(bounds); });
    }

    /// <summary>Pauses the program (<c>suspend</c>): the queued moves finish first.</summary>
    public Task PauseAsync() => _session.SendAsync(JobSuspension.SuspendCommand);

    /// <summary>
    /// Continues a paused program (the head goes back to where it paused first) or one in a feed hold, such as a job
    /// waiting for the go (<see cref="WaitForGo"/>).
    /// </summary>
    public Task ResumeAsync() => JobGate.IsHeld(_session.Status)
        ? _session.RealtimeAsync(JobGate.Release, "~ (cycle start / resume)")
        : _session.SendAsync(JobSuspension.ResumeCommand);

    /// <summary>
    /// Ends the program: the spindle stops and the remaining moves are dropped. In a feed hold the machine reads
    /// <c>abort</c> only once the waiting move goes on, so the hold is released right after it.
    /// </summary>
    /// <param name="mayMove">
    /// Letting the hold go lets the head finish the move that waits (<see cref="JobGate"/>). False: such a stop is
    /// refused and nothing is sent; the machine stands still in the hold meanwhile.
    /// </param>
    /// <exception cref="LocalizedException">The machine is held, and nothing may move.</exception>
    public async Task StopAsync(bool mayMove = true)
    {
        var held = JobGate.IsHeld(_session.Status);
        if (held && !mayMove) throw new LocalizedException(HostTexts.Of("Stop.Held"));
        StopRequestedUtc = DateTime.UtcNow;
        await _session.SendAsync(JobCommands.Abort);
        if (held) await _session.RealtimeAsync(JobGate.Release, "~ (lets the abort through)");
    }

    /// <summary>Continues a job that waits for the go (<see cref="WaitForGo"/>) or is paused.</summary>
    public Task ContinueAsync() => ResumeAsync();

    /// <param name="setup">The setup it runs with: its options are used as saved (the caller sets them). Without
    /// one, see <see cref="ChooseWithoutSetup"/>.</param>
    /// <param name="file">The setup's file it is, when it is one.</param>
    private void Use(IProgramSource source, byte[] content, GCodeAnalysis analysis, Setup? setup, SetupFile? file)
    {
        Program = new SelectedProgram(source, content, analysis);
        ForgetRestart();
        if (setup is null) (setup, file) = ChooseWithoutSetup(Program);
        else (_optionsSetupId, _optionsFileId) = (setup.Id, file?.Id);
        (Setup, SetupFile) = (setup, file);
        _optionsProgram = analysis;
        LastError = null;
        Show();
        _session.NotifyChanged();
    }

    /// <summary>
    /// A program chosen without naming a setup. The one the options were last chosen for (run again, resumed, picked
    /// once more) is what it was: its setup's file if it was one, with the options as they are and the Z probe where
    /// it was set. Any other program gets the machine's own options when those set here are a setup's, and the Z
    /// probe in its middle, as an offset from another program's corner means nothing for it.
    /// </summary>
    /// <returns>The setup and the file it is still, if any.</returns>
    private (Setup? Setup, SetupFile? File) ChooseWithoutSetup(SelectedProgram program)
    {
        if (_optionsProgram?.HasLinesOf(program.Analysis) == true) return SetupOfOptions();
        if (_optionsSetupId is not null) Options = _store.Get(_session.Address);
        (_optionsSetupId, _optionsFileId) = (null, null);
        if (Options.ZProbe && !Options.ZProbeFromWorkOrigin && program.Bounds is { } bounds) Options.ZProbeAtCenterOf(bounds);
        return (null, null);
    }

    /// <summary>The setup the options came from and its file, as they are stored now; none once they are deleted.</summary>
    private (Setup? Setup, SetupFile? File) SetupOfOptions()
    {
        if (_optionsSetupId is not { } setupId || _library.Find(setupId) is not { IsDeleted: false } setup) return (null, null);
        return (setup, _optionsFileId is { } fileId && _library.FindFile(fileId) is { IsDeleted: false } file ? file : null);
    }

    /// <summary>The chosen program goes on the job's timeline, unless a job is running.</summary>
    private void Show()
    {
        if (_tracker.IsPlaying || Program is not { } program) return;
        _tracker.ShowProgram(program.Source.FileName, program.Analysis, () => Program is null ? null : Plan().Preparation);
    }

    private async Task RunAsync(JobStartPlan plan, SelectedProgram program)
    {
        var replies = new ConcurrentQueue<string>();
        void Collect(string text) => replies.Enqueue(text.Trim());
        _session.TextReceived += Collect;
        _tracker.ExpectPreparation(plan.Preparation);
        var playing = false;
        var held = false;
        try
        {
            _session.Note($"Starting {program.Source.FileName} ({program.Source.Describe()})");
            if (plan.HoldFirst) held = await HoldAsync();
            foreach (var command in plan.Commands) await _session.SendAsync(command);
            var status = await _session.WaitForStatusAsync(s => s.IsPlaying || JobSuspension.HasState(s, "Alarm"), StartTimeout);
            // Not homed: the machine refuses with an alarm, which also drops the queued commands.
            if (!status.IsPlaying) throw new LocalizedException(HostTexts.Of("Start.Alarm", _session.AlarmText));
            playing = true;
        }
        catch (TimeoutException)
        {
            var answer = replies.LastOrDefault(r => r.Length > 0 && r != "ok" && !r.StartsWith("Command buffered", StringComparison.Ordinal));
            throw new LocalizedException(answer is null ? HostTexts.Of("Start.NotStarted") : HostTexts.Of("Start.NotStartedAnswer", answer));
        }
        finally
        {
            _session.TextReceived -= Collect;
            if (!playing) _tracker.ExpectPreparation(null); // a later job started elsewhere is not this one
            if (held && !playing) await _session.RealtimeAsync(JobGate.Release, "~ (the start failed, the feed hold goes)");
        }
    }

    /// <summary>The feed hold of the gate, sent while the machine is idle; true once the machine reports it.</summary>
    /// <exception cref="InvalidOperationException">The machine did not take the feed hold.</exception>
    private async Task<bool> HoldAsync()
    {
        await _session.RealtimeAsync(JobGate.Hold, "! (feed hold: the job waits for the go)");
        try
        {
            await _session.WaitForStatusAsync(JobGate.IsHeld, HoldTimeout);
            return true;
        }
        catch (TimeoutException)
        {
            throw new LocalizedException(HostTexts.Of("Start.NoFeedHold"));
        }
    }

    /// <summary>
    /// Chooses a program off the caller's thread: reading and analysing a large file takes seconds, and whoever asked
    /// (a dashboard) has to stay free to show that. <see cref="Phase"/> is <see cref="JobControlPhase.Loading"/> and
    /// <see cref="LoadingFileName"/> names the file meanwhile, on every dashboard, and nothing else is chosen or
    /// started. A failure is the caller's: it is thrown, not kept in <see cref="LastError"/>.
    /// </summary>
    /// <exception cref="LocalizedException">Another program is being chosen or started.</exception>
    private async Task ChooseAsync(string fileName, Action choose)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) throw new LocalizedException(HostTexts.Of("Job.Busy"));
        LastError = null;
        LoadingFileName = fileName;
        SetPhase(JobControlPhase.Loading);
        try
        {
            await Task.Run(choose);
        }
        finally
        {
            LoadingFileName = null;
            Interlocked.Exchange(ref _busy, 0);
            SetPhase(JobControlPhase.None);
        }
    }

    private async Task RunExclusiveAsync(JobControlPhase phase, Func<Task> action)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            LastError = HostTexts.Of("Job.Busy");
            _session.NotifyChanged();
            return;
        }
        LastError = null;
        SetPhase(phase);
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            LastError = Text.Of(ex);
            _session.Note($"Job: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            SetPhase(JobControlPhase.None);
        }
    }

    private void SetPhase(JobControlPhase phase)
    {
        Phase = phase;
        _session.NotifyChanged();
    }
}

/// <summary>One <see cref="JobControl"/> per machine session.</summary>
public sealed class JobControls(JobTrackers trackers, GCodeCache cache, JobOptionsStore store, SetupLibrary library, CameraService camera)
{
    private readonly ConcurrentDictionary<string, JobControl> _controls = new(StringComparer.OrdinalIgnoreCase);

    public JobControl Get(MachineSession session) =>
        _controls.GetOrAdd(session.Address, _ => new JobControl(session, trackers.Get(session), cache, store, library, camera));
}
