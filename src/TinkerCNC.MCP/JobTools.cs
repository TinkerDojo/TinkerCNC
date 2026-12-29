using TinkerCNC.Programs;

namespace TinkerCNC.MCP;

/// <summary>
/// The job of a machine: what is set up to run, starting, pausing and stopping it, keeping it in a setup, and going on
/// with one that was cut off.
/// </summary>
[McpServerToolType]
public sealed class JobTools(Workspace workspace, JobControls controls, JobTrackers trackers, JobQueues queues, JobRecoveries recoveries)
{
    [McpServerTool(Name = "get_job", Title = "Read the job", ReadOnly = true, OpenWorld = false)]
    [Description("Says everything about a machine's job: the program chosen to start next (where it came from, the area it cuts, its tools and operations, the estimated time), the start options as they are, the job options this machine has with their keys, the setup it belongs to and whether the options differ from it, what a start would do and why it cannot start right now; the running job (line, percent, elapsed and remaining time, operation, what it waits for); a job that was cut off and can be resumed; the job that ended last. Sends nothing to the machine.")]
    public Task<CallToolResult> GetJob(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Job"), session.Address);
        var (control, tracker) = (controls.Get(session), trackers.Get(session));
        return new
        {
            machine = session.Address,
            connection = Answers.Connection(session),
            busy = control.IsBusy ? control.Phase : (JobControlPhase?)null,
            running = JobAnswers.Run(session, control, tracker, queues.Get(session)),
            program = JobAnswers.Program(control, tracker),
            options = control.Options,
            machine_job_options = control.Modes.Select(m => new
            {
                key = m.Key,
                name = m.Name.ToString(),
                about = m.Description.ToString(),
                on = control.Options.IsOn(m),
            }).ToList(),
            setup = JobAnswers.Setup(control),
            start = JobAnswers.Start(control),
            last_start_failed = control.LastError?.ToString(),
            last_timelapse = control.Timelapse.LastPath is { } path ? Path.GetFileName(path) : null,
            lost_job = JobAnswers.Lost(recoveries.Get(session), tracker),
            last_job = JobAnswers.Last(tracker),
        };
    });

    // ---------- the start options ----------

    [OwnStep("Start options are only read when a job starts; nothing is sent to the machine before that.")]
    [McpServerTool(Name = "set_job_options", Title = "Change the start options", Destructive = false, OpenWorld = false)]
    [Description("Changes start options of the job that is set up on a machine: only those named, the others stay. Switching the Z probe on puts its point in the middle of the program unless an offset is given too; changing what its offset counts from keeps the point. A loaded setup keeps its own options until save_job_changes. Refused while a job is being started or runs, and when a number is outside its limits. Nothing is sent to the machine: the options count when the job starts.")]
    public Task<CallToolResult> SetJobOptions(
        [Description("The machine, by address or name.")] string machine,
        [Description("The options to change, under the names get_job gives them.")] JobOptionChanges options) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        if (options.IsEmpty) throw new LocalizedException(Text.Plain("Name at least one option to change."));
        var control = controls.Get(session);
        control.ChangeOptions(options.ApplyTo, options.ZProbe, options.ZProbeFromWorkOrigin,
            zProbePointGiven: options.ZProbeOffsetX is not null || options.ZProbeOffsetY is not null,
            // The dashboard hands over what is typed into a field, which says itself what is wrong with it.
            withinLimits: workspace.Actor.Ai);
        workspace.Did(McpTexts.Of("Did.JobOptions"), session.Address);
        return JobAnswers.Chosen(session, control);
    });

    [OwnStep("Only moves the point the next start would probe; nothing is sent to the machine before that.")]
    [McpServerTool(Name = "center_z_probe", Title = "Probe in the middle of the program", Destructive = false, OpenWorld = false)]
    [Description("Puts the point of the auto Z probe in the middle of the loaded program's area, counted from the program's front left corner. Does not switch the Z probe on (set_job_options does) and moves nothing: the machine probes when the job starts.")]
    public Task<CallToolResult> CenterZProbe(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.CenterZProbe();
        workspace.Did(McpTexts.Of("Did.JobOptions"), session.Address);
        return JobAnswers.Chosen(session, control);
    });

    // ---------- the run ----------

    [UserStep]
    [McpServerTool(Name = "start_job", Title = "Start the job", Destructive = false, OpenWorld = false)]
    [Description("Starts the loaded program on the machine at once, with the start options as they are: the file is uploaded where needed, the work origin is set and the stock is probed as chosen, then the machine cuts. It does not wait for the go as queued jobs do; entries waiting in the queue follow it, each waiting for the go. Read get_job first: it says what the start will do and why it cannot start. Refused when the program or its options change while the user is asked." + UserStepAttribute.Note)]
    public Task<CallToolResult> StartJob(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var (control, queue) = (controls.Get(session), queues.Get(session));
        if (JobAnswers.WhyNotStart(control) is { } reason) throw new LocalizedException(reason);
        var (program, options, plan) = (control.Program!, control.Options.Clone(), control.Plan());
        var step = McpTexts.Of("Did.StartJob", program.Source.FileName);
        var waiting = queue.Listed.Count(i => i.Entry.State == Queue.QueueEntryState.Pending);
        await workspace.ConfirmAsync(step, stop, session.Address, wording: StartQuestion.Lines(control, trackers.Get(session), plan, waiting));

        // The yes was for this program with these options and nothing else, and it can come minutes later.
        if (JobAnswers.WhyNotStart(control) is { } since) throw new LocalizedException(since);
        if (!ReferenceEquals(control.Program, program) || !OptionColumns.Same(control.Options, options) || !control.Plan().Commands.SequenceEqual(plan.Commands))
            throw new LocalizedException(McpTexts.Of("Job.ChangedMeanwhile"));
        await queue.StartJobAsync();
        if (control.LastError is { } error) throw new LocalizedException(error);
        workspace.Did(step, session.Address);
        return new { machine = session.Address, started = program.Source.FileName, queue_entry = queue.Current?.Id };
    });

    [OwnStep("The program stops by itself after the moves the machine already holds, and can go on from there.")]
    [McpServerTool(Name = "pause_job", Title = "Pause the job", Destructive = false, OpenWorld = false)]
    [Description("Pauses the running program: the machine finishes the moves it has already queued and then waits (state Pause). To stop the motion at once use hold_machine. A machine that has a pause routine in its own configuration runs it then, for example to lift the head. resume_job lets the program go on.")]
    public Task<CallToolResult> PauseJob(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var control = controls.Get(session);
        if (control.WhyNotPause is { } reason) throw new LocalizedException(reason);
        await control.PauseAsync();
        workspace.Did(McpTexts.Of("Did.PauseJob"), session.Address);
        return new { machine = session.Address, sent = JobSuspension.SuspendCommand };
    });

    [UserStep]
    [McpServerTool(Name = "resume_job", Title = "Resume the job", Destructive = false, OpenWorld = false)]
    [Description("Lets a paused or held program go on: after a pause the head first goes back to where it paused, after a hold the waiting move goes on at once. For a queued job that waits before its first move this is the go. A job that was cut off is not resumed with this: load_lost_job prepares that one." + UserStepAttribute.Note)]
    public Task<CallToolResult> ResumeJob(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var control = controls.Get(session);
        if (control.WhyNotResume is { } reason) throw new LocalizedException(reason);
        var step = McpTexts.Of("Did.ResumeJob");
        var asked = Standstill.Of(session, queues.Get(session), trackers.Get(session));
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [asked.WhatResumingDoes]);
        if (control.WhyNotResume is { } since) throw new LocalizedException(since);
        RequireSame(asked, session);
        await control.ResumeAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, resumed = asked.Program };
    });

    // Its own step for an AI only while nothing moves with it: JobControl.StopAsync lets go of a feed hold, and the
    // move that waits in it can then still be finished. That case is refused here and is stop_held_job's.
    [OwnStep("Drops the rest of the program and switches the spindle off; moves nothing. In a feed hold, where it could, an AI is refused.")]
    [McpServerTool(Name = "stop_job", Title = "Stop the job", Destructive = false, OpenWorld = false)]
    [Description("Ends the running program (abort): the spindle stops and the rest of the program is dropped. It cannot be continued with resume_job; get_job then offers it as a lost job that can be resumed at its line. Use hold_machine to stop the motion at once. While the machine is held it stands still, and stopping would let go of the hold: an AI is refused then, and stop_held_job asks the user.")]
    public Task<CallToolResult> StopJob(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var control = controls.Get(session);
        if (control.WhyNotStop is { } reason) throw new LocalizedException(reason);
        await control.StopAsync(mayMove: !workspace.Actor.Ai);
        workspace.Did(McpTexts.Of("Did.StopJob"), session.Address);
        return new { machine = session.Address, sent = Jobs.JobCommands.Abort };
    });

    [UserStep]
    [McpServerTool(Name = "stop_held_job", Title = "Stop a held job", Destructive = false, OpenWorld = false)]
    [Description("Ends the running program while the machine is in a feed hold, also a queued job that waits for the go. The machine reads the stop only once the hold is let go, so the head may finish the move that waits. A program that is not held is ended with stop_job." + UserStepAttribute.Note)]
    public Task<CallToolResult> StopHeldJob(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var control = controls.Get(session);
        if (control.WhyNotStop is { } reason) throw new LocalizedException(reason);
        var asked = Standstill.Of(session, queues.Get(session), trackers.Get(session));
        if (!asked.Held) throw new LocalizedException(Text.Plain("The machine is not held. End the program with stop_job."));
        var step = McpTexts.Of("Did.StopHeldJob");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.StopHeld")]);
        if (control.WhyNotStop is { } since) throw new LocalizedException(since);
        RequireSame(asked, session);
        await control.StopAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, sent = Jobs.JobCommands.Abort, stopped = asked.Program };
    });

    // ---------- keeping it in a setup ----------

    [OwnStep("Saves the program and the options in the app's library; nothing is sent to the machine.")]
    [McpServerTool(Name = "save_job_to_setup", Title = "Save the job to a setup", Destructive = false, OpenWorld = false)]
    [Description("Adds the loaded program to a setup as one of its files (unless it is one already) and makes the job that setup's. With store_options the setup takes the start options as they are set now, for all its files; without it the job takes the setup's options and those set now are dropped. Exception: with the setup that is loaded already, changed options stay as they are, still unsaved. Of a job that begins later or resumes, the whole file is saved.")]
    public Task<CallToolResult> SaveJobToSetup(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the setup (list_setups lists them).")] long setup,
        [Description("Store the options as they are set now in the setup, in place of its own.")] bool store_options = false) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.SaveToSetup(setup, store_options);
        workspace.Did(McpTexts.Of("Did.SaveJobToSetup", control.WholeFileName, control.Setup?.Name), session.Address, setup);
        return Saved(session, control);
    });

    [OwnStep("Creates a setup in the app's library; nothing is sent to the machine.")]
    [McpServerTool(Name = "save_job_as_setup", Title = "Save the job as a new setup", Destructive = false, OpenWorld = false)]
    [Description("Creates a setup with the start options as they are set now and the loaded program as its first file; the job is that setup's afterwards. Refused when another setup has the name. Of a job that begins later or resumes, the whole file is saved.")]
    public Task<CallToolResult> SaveJobAsSetup(
        [Description("The machine, by address or name.")] string machine,
        [Description("The new setup's name, up to 120 characters.")] string name,
        [Description("Notes for the setup: the stock, how it is clamped, the tools.")] string notes = "") => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.SaveAsNewSetup(name, notes);
        workspace.Did(McpTexts.Of("Did.SaveJobAsSetup", control.Setup?.Name), session.Address, control.Setup?.Id);
        return Saved(session, control);
    });

    [OwnStep("Stores options in the app's library; nothing is sent to the machine.")]
    [McpServerTool(Name = "save_job_changes", Title = "Save the options to the setup", Destructive = false, OpenWorld = false)]
    [Description("Stores the start options as they are set now in the loaded setup, in place of those it had: every file of that setup runs with them from then on. The setup's files stay as they are.")]
    public Task<CallToolResult> SaveJobChanges(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.SaveChanges();
        workspace.Did(McpTexts.Of("Did.SaveJobChanges", control.Setup?.Name), session.Address, control.Setup?.Id);
        return Saved(session, control);
    });

    [OwnStep("Puts start options back to those the setup has stored; nothing is sent to the machine.")]
    [McpServerTool(Name = "revert_job_changes", Title = "Put the setup's options back", Destructive = false, OpenWorld = false)]
    [Description("Puts the start options back to those stored in the loaded setup; what was changed since is dropped. The setup itself and the loaded program stay as they are.")]
    public Task<CallToolResult> RevertJobChanges(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.RevertChanges();
        workspace.Did(McpTexts.Of("Did.RevertJobChanges", control.Setup?.Name), session.Address, control.Setup?.Id);
        return JobAnswers.Chosen(session, control);
    });

    // ---------- a job that was cut off ----------

    [OwnStep("Makes the copy that goes on at that line and puts it on the job card; nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "load_lost_job", Title = "Load the job that was cut off", Destructive = false, OpenWorld = false)]
    [Description("Loads the job that did not run to its end (get_job names it as lost_job) to go on at the line where it was last seen: a copy of its program that first brings the machine back there. Probing is off and the work origin is the one the job had. Refused when the program is no longer kept, the machine's Z zero is no longer the job's, or the way back is not known. Nothing starts: start_job does that. If the machine was switched off, it has to be homed first.")]
    public Task<CallToolResult> LoadLostJob(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var recovery = recoveries.Get(session);
        var lost = recovery.Offered;
        await recovery.LoadAsync();
        workspace.Did(McpTexts.Of("Did.LoadLostJob", lost.FileName, lost.Line), session.Address);
        return JobAnswers.Chosen(session, controls.Get(session));
    });

    [OwnStep("Makes the copy that resumes the job anew, with or without the measuring; nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "set_resume_measuring", Title = "Measure the tool again when resuming", Destructive = false, OpenWorld = false)]
    [Description("Chooses whether a job that was cut off measures its tool again before it goes down to where it stopped (load_lost_job; on unless switched off). It makes up for a machine that homes a little differently after it was switched off, and for a tool that moved in the collet. Off, the tool length the machine kept is used, and it is refused when that is not the stopped job's. A resume that is loaded already is made anew. Nothing starts.")]
    public Task<CallToolResult> SetResumeMeasuring(
        [Description("The machine, by address or name.")] string machine,
        [Description("Whether the tool is measured again.")] bool measure) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.RequirePreparing();
        await control.SetResumeMeasuresToolAsync(measure);
        workspace.Did(measure ? McpTexts.Of("Did.ResumeMeasures") : McpTexts.Of("Did.ResumeMeasuresNot"), session.Address);
        return JobAnswers.Chosen(session, control);
    });

    [UserStep]
    [McpServerTool(Name = "discard_lost_job", Title = "Forget the job that was cut off", Destructive = false, OpenWorld = false)]
    [Description("Forgets where the job that did not run to its end stopped: it can no longer be resumed at that line. The program itself, its setup and what is loaded stay as they are." + UserStepAttribute.Note)]
    public Task<CallToolResult> DiscardLostJob(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var recovery = recoveries.Get(session);
        var lost = recovery.Offered;
        var step = McpTexts.Of("Did.DiscardLostJob", lost.FileName);
        await workspace.ConfirmAsync(step, stop, session.Address, forGood: true, wording: [McpTexts.Of("Ask.DiscardLostJob", lost.Line, lost.LineCount)]);
        if (recovery.Offered.RecordedUtc != lost.RecordedUtc) throw new LocalizedException(McpTexts.Of("Job.ChangedMeanwhile"));
        recovery.Discard();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, forgotten = lost.FileName };
    });

    private static object Saved(MachineSession session, JobControl control) => new
    {
        machine = session.Address,
        setup = control.Setup?.Id,
        name = control.Setup?.Name,
        file = control.SetupFile?.Id,
        options_differ_from_setup = control.SetupChanged,
    };

    private void RequireSame(Standstill asked, MachineSession session)
    {
        if (workspace.Actor.Ai && Standstill.Of(session, queues.Get(session), trackers.Get(session)) != asked)
            throw new LocalizedException(McpTexts.Of("Job.ChangedMeanwhile"));
    }

    /// <summary>
    /// What stands still on a machine. The user's yes is for exactly that: a question can stay open for two minutes,
    /// and by then another job may be the one that waits.
    /// </summary>
    /// <param name="Program">The file that runs.</param>
    /// <param name="Held">In a feed hold; otherwise paused.</param>
    /// <param name="Go">The queued job that waits for the go; null when none does.</param>
    private sealed record Standstill(string? Program, int? Line, bool Held, string? Go)
    {
        public static Standstill Of(MachineSession session, JobQueue queue, JobTracker tracker) => new(
            tracker.File?.FileName, tracker.CurrentLine, Jobs.JobGate.IsHeld(session.LiveStatus), queue.WaitingForGo ? queue.CurrentItem?.Label ?? "" : null);

        public Text WhatResumingDoes => Go is not null ? McpTexts.Of("Ask.Resume.Go", Go)
            : Held ? McpTexts.Of("Ask.Resume.Held")
            : McpTexts.Of("Ask.Resume.Paused");
    }
}
