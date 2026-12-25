using System.Text;
using TinkerCNC.GCode;
using TinkerCNC.Jobs;
using TinkerCNC.Recovery;

namespace TinkerCNC.Host;

/// <summary>
/// Running a job again, also from one of its tool operations (<see cref="ProgramRestart"/>): after a job ended early,
/// the chosen program is trimmed to begin at that operation, with probing off and the work origin kept, since the
/// piece has not moved. The whole program stays at hand to go back to, and so do the options it runs with
/// (<see cref="WholeRunOptions"/>): what a restart switches off belongs to that one run.
/// </summary>
public sealed partial class JobControl
{
    private SelectedProgram? _wholeProgram; // the program before it was trimmed for a restart
    private JobStartOptions? _optionsBeforeRestart; // the options before a restart or resume switched probing off

    /// <summary>
    /// The options a run of the whole file has: those set here, with what a restart or a resume switched off (scan
    /// margin, Z probe, leveling, the work origin) as it was before. They are what the whole file gets back, what a
    /// setup stores and what is remembered for the machine.
    /// </summary>
    public JobStartOptions WholeRunOptions =>
        _optionsBeforeRestart is { } before ? WithProbingOf(Options.Clone(), before) : Options;

    /// <summary>The tool operation the chosen program begins at, when it is a restart; null for the whole file.</summary>
    public ToolSegment? StartSegment { get; private set; }

    /// <summary>
    /// The restart switched auto leveling off: the rest of a leveled job then runs without the height map, which the
    /// person starting it has to know.
    /// </summary>
    public bool RestartDroppedLeveling { get; private set; }

    /// <summary>The stopped job the chosen program resumes (<see cref="LoadResume"/>); null otherwise.</summary>
    public JobSnapshot? Resuming { get; private set; }

    /// <summary>What the resume copy does before the program's own lines (<see cref="ProgramResume"/>).</summary>
    public IReadOnlyList<string> ResumePreamble { get; private set; } = [];

    /// <summary>The height map the resume copy follows (the stopped job's, worked into the program); null when none.</summary>
    public MeasuredHeightMap? ResumeHeightMap { get; private set; }

    /// <summary>
    /// A resume measures its tool again before going down (<see cref="ResumeContext.MeasureTool"/>); on until switched
    /// off (<see cref="SetResumeMeasuresToolAsync"/>).
    /// </summary>
    public bool ResumeMeasuresTool { get; private set; } = true;

    /// <summary>The resume copy's line by which it has measured its tool again; null when it does not measure it.</summary>
    public int? ResumeToolMeasuredByLine { get; private set; }

    /// <summary>The operations of the whole program a start can begin at (the chosen program's, trimmed or not).</summary>
    public IReadOnlyList<ToolSegment> Operations => (_wholeProgram ?? Program)?.Analysis.Segments ?? [];

    /// <summary>The chosen program before it was trimmed for a restart, or the chosen program itself.</summary>
    public SelectedProgram? WholeProgram => _wholeProgram ?? Program;

    /// <summary>The file the chosen program was trimmed from, or the chosen file itself.</summary>
    public string? WholeFileName => (_wholeProgram ?? Program)?.Source.FileName;

    /// <summary>
    /// Begins the chosen program at the operation with that index (null or 0: the whole file). Beginning later
    /// switches scan margin, Z probe and leveling off and keeps the work origin; the options can be changed again
    /// afterwards. Back at the whole file, those four are as they were before.
    /// </summary>
    public Task StartFromAsync(int? segmentIndex) =>
        ChooseAsync(WholeFileName ?? throw new LocalizedException(HostTexts.Of("Program.ChooseFirst")), () => BeginAt(segmentIndex));

    private void BeginAt(int? segmentIndex)
    {
        var whole = _wholeProgram ?? Program ?? throw new LocalizedException(HostTexts.Of("Program.ChooseFirst"));
        if (segmentIndex is not { } index || index <= 0)
        {
            Program = whole;
            ForgetRestart();
        }
        else
        {
            Resuming = null;
            ResumeHeightMap = null;
            ResumeToolMeasuredByLine = null;
            if (index >= whole.Analysis.Segments.Count) throw new LocalizedException(HostTexts.Of("Restart.NoSuchOperation"));
            var segment = whole.Analysis.Segments[index];
            var restart = ProgramRestart.From(whole.Analysis, whole.Source.FileName, segment);
            Program = new SelectedProgram(
                new LocalProgram(restart.FileName, restart.Content, restart.Description), restart.Content,
                _cache.Add(restart.FileName, restart.Content));
            _wholeProgram = whole;
            StartSegment = segment;
            RestartDroppedLeveling |= Options.Leveling; // stays set when another operation is chosen next
            SwitchProbingOff();
        }
        LastError = null;
        Show();
        _session.NotifyChanged();
    }

    /// <summary>
    /// Chooses the program of the job that ended last again, with the options as they are: as the file on the
    /// machine when the machine named it, otherwise as a copy to upload.
    /// </summary>
    /// <param name="fromSegment">Index of the tool operation to begin at (<see cref="StartFromAsync"/>); null: the whole file.</param>
    public Task LoadLastRunAsync(int? fromSegment = null)
    {
        var run = _tracker.LastRun ?? throw new LocalizedException(HostTexts.Of("Restart.NoLastJob"));
        var analysis = run.Analysis ?? throw new LocalizedException(HostTexts.Of("Restart.LastProgramUnknown"));
        var name = run.FileName ?? "program.nc";
        return ChooseAsync(name, () =>
        {
            var content = Encoding.UTF8.GetBytes(string.Join('\n', analysis.Lines) + "\n");
            IProgramSource source = run.Path is { } path && path.StartsWith('/') ? new MachineProgram(path) : new LocalProgram(name, content, HostTexts.Of("Program.LastJob"));
            Use(source, content, analysis, setup: null, file: null);
            if (fromSegment is { } index) BeginAt(index);
        });
    }

    /// <summary>
    /// Chooses a stopped job again, to resume it at the line where it was last seen (<see cref="JobRecovery"/>): a copy
    /// that brings the machine back there first (<see cref="ProgramResume"/>). Probing and leveling are off and the
    /// work origin is the one the job had; the whole program stays at hand for further runs (the queue's repeats). A
    /// job that ran with a height map follows it on (the map stored with the snapshot, placed by its work zero).
    /// </summary>
    /// <exception cref="LocalizedException">
    /// The program is no longer in the cache, the machine's travel is unknown, the machine's Z zero is no longer the
    /// job's, where the tool was before that line is not known (the program moved in machine coordinates, <c>G53</c>),
    /// or the height map can't be placed under the rest of the program (<see cref="HeightMapCompensation"/>); nothing
    /// is chosen then.
    /// </exception>
    public Task LoadResumeAsync(JobSnapshot snapshot, GCodeAnalysis program) => LoadResumeAsync(snapshot, program, ResumeMeasuresTool);

    /// <summary>
    /// Switches measuring the tool again on or off for the resume chosen (<see cref="ResumeMeasuresTool"/>) and makes
    /// its copy anew. Off, the tool's length is checked against the stopped job's instead; a resume that check refuses
    /// stays as it was, measuring.
    /// </summary>
    public Task SetResumeMeasuresToolAsync(bool on)
    {
        if (Resuming is not { } snapshot || _wholeProgram is not { } whole)
        {
            ResumeMeasuresTool = on;
            _session.NotifyChanged();
            return Task.CompletedTask;
        }
        return LoadResumeAsync(snapshot, whole.Analysis, on);
    }

    private Task LoadResumeAsync(JobSnapshot snapshot, GCodeAnalysis program, bool measureTool)
    {
        var travel = _session.Limits.Travel ?? throw new LocalizedException(_session.Limits.Error ?? HostTexts.Of("Limits.Unknown"));
        return ChooseAsync(snapshot.FileName, () => Resume(snapshot, program, travel, measureTool));
    }

    private void Resume(JobSnapshot snapshot, GCodeAnalysis program, Motion.MachineTravel travel, bool measureTool)
    {
        var content = Encoding.UTF8.GetBytes(string.Join('\n', program.Lines)); // the lines end with an empty one when the file ended with a line break
        var heightMap = snapshot.WorkZero is not null ? snapshot.HeightMap : null;
        var resume = ProgramResume.From(program, snapshot.FileName, snapshot.Line,
            new ResumeContext(travel.ClearanceZ, snapshot.WorkZero, HeightMap: heightMap, MachineWorkZero: _session.Status?.WorkZero,
                ToolThen: snapshot.Tool, ToolNow: _session.Status?.ToolLength, MeasureTool: measureTool));
        Use(new LocalProgram(snapshot.FileName, content, HostTexts.Of("Program.Stopped")), content, program, setup: null, file: null);
        _wholeProgram = Program;
        Program = new SelectedProgram(new LocalProgram(resume.FileName, resume.Content, resume.Description), resume.Content,
            _cache.Add(resume.FileName, resume.Content));
        Resuming = snapshot;
        ResumePreamble = resume.Preamble ?? [];
        ResumeHeightMap = heightMap;
        ResumeMeasuresTool = measureTool;
        ResumeToolMeasuredByLine = resume.ToolMeasuredByLine;
        SwitchProbingOff();
        Show();
        _session.NotifyChanged();
    }

    /// <summary>How long the machine has to stop following its height map after <c>M370</c>.</summary>
    private static readonly TimeSpan MapOffTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Before a resume that has the height map worked in (<see cref="ResumeHeightMap"/>): a machine that still follows
    /// a map (it kept or reloaded one) is told to drop it (<c>M370</c>, also the copy's first line), and the resume
    /// starts only once the status no longer shows one (<see cref="StatusReport.FollowsHeightMap"/>): a map left on
    /// would correct every height twice.
    /// </summary>
    /// <exception cref="LocalizedException">The machine still follows a map after <see cref="MapOffTimeout"/>.</exception>
    private async Task SwitchMachineMapOffAsync()
    {
        if (ResumeHeightMap is null || _session.Status?.FollowsHeightMap != true) return;
        _session.Note("Resume: the machine still follows a height map; switching it off (M370)");
        await _session.SendAsync(HeightMap.Clear);
        try
        {
            await _session.WaitForStatusAsync(status => !status.FollowsHeightMap, MapOffTimeout);
        }
        catch (TimeoutException)
        {
            throw new LocalizedException(HostTexts.Of("Resume.MachineMapStillOn", HeightMap.Clear));
        }
        _session.Note("Resume: the machine no longer follows a height map");
    }

    /// <summary>
    /// A restart or a resume begins where the piece already is: nothing is probed and the work origin stays. What was
    /// set before is kept for the whole file (<see cref="WholeRunOptions"/>).
    /// </summary>
    private void SwitchProbingOff()
    {
        _optionsBeforeRestart ??= Options.Clone();
        Options.ScanMargin = Options.ZProbe = Options.Leveling = false;
        Options.WorkOrigin = WorkOriginChoice.Keep;
    }

    /// <summary>Other options take the place of those set here; a restart or resume that is chosen keeps its probing off.</summary>
    private void TakeOptions(JobStartOptions options)
    {
        var restarting = _optionsBeforeRestart is not null;
        _optionsBeforeRestart = null;
        Options = options.Clone();
        if (restarting) SwitchProbingOff();
    }

    private static JobStartOptions WithProbingOf(JobStartOptions options, JobStartOptions source)
    {
        (options.ScanMargin, options.ZProbe, options.Leveling, options.WorkOrigin) =
            (source.ScanMargin, source.ZProbe, source.Leveling, source.WorkOrigin);
        return options;
    }

    /// <summary>The whole file is chosen again, or another program: what the restart switched off is as it was before.</summary>
    private void ForgetRestart()
    {
        if (_optionsBeforeRestart is { } before) WithProbingOf(Options, before);
        _optionsBeforeRestart = null;
        _wholeProgram = null;
        StartSegment = null;
        RestartDroppedLeveling = false;
        Resuming = null;
        ResumePreamble = [];
        ResumeHeightMap = null;
        ResumeToolMeasuredByLine = null;
    }
}
