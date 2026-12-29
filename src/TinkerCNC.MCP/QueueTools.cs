using TinkerCNC.Host.Localization;
using TinkerCNC.Queue;

namespace TinkerCNC.MCP;

/// <summary>Which way an entry of the queue moves by one place.</summary>
public enum QueueDirection
{
    /// <summary>Runs one place earlier.</summary>
    Up,
    /// <summary>Runs one place later.</summary>
    Down,
}

/// <summary>
/// The queue of a machine: jobs that run one after the other. Preparing it is an AI's own work, also while it runs:
/// every job the queue starts is held before anything moves (<see cref="JobQueue"/>) and waits for the go, which is the
/// user's to give.
/// </summary>
[McpServerToolType]
public sealed class QueueTools(Workspace workspace, JobQueues queues, JobTrackers trackers, SetupLibrary library, GivenFiles files)
{
    // ---------- reading ----------

    [McpServerTool(Name = "list_queue", Title = "Read the queue", ReadOnly = true, OpenWorld = false)]
    [Description("Reads the queue of a machine: its entries in the order they run, each with its id, file, setup, state (pending, running, failed), how often it runs, how many runs are done, and why it failed; whether the queue runs, which job it is at, whether that job waits for the go and what for, why the queue stopped, and how many jobs are done and wait. Entries whose runs are all done are only counted. Sends nothing to the machine.")]
    public Task<CallToolResult> ListQueue(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var (session, queue) = Of(machine);
        workspace.Looking(McpTexts.Of("Looking.Queue"), session.Address);
        return QueueAnswers.Queue(session, queue);
    });

    [McpServerTool(Name = "get_queue_entry", Title = "Read an entry of the queue", ReadOnly = true, OpenWorld = false)]
    [Description("Reads one entry of a machine's queue: what list_queue says about it, the start options it runs with (its setup's as they are now, or its own when the job was started on the Job card), and the tool operations of its file with their numbers, tools, lines and estimated seconds. A failed entry can be retried from one of those operations (retry_queue_entry). Sends nothing to the machine.")]
    public Task<CallToolResult> GetQueueEntry(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        var item = Item(queue, entry);
        workspace.Looking(McpTexts.Of("Looking.Queue"), session.Address, item.Entry.SetupId);
        var operations = await queue.OperationsOfAsync(entry);
        return new
        {
            machine = session.Address,
            entry = QueueAnswers.Entry(queue, item),
            queued = item.Entry.CreatedUtc,
            options_are = item.Entry.Options is null ? "the setup's" : "its own",
            options = item.Entry.Options ?? (item.Entry.SetupId is { } setup ? library.Find(setup)?.Options : null),
            operations = operations.Select(o => new
            {
                operation = o.Index,
                name = o.Label,
                tool = o.ToolNumber,
                start_line = o.StartLine,
                end_line = o.EndLine,
                seconds = Math.Round(o.Seconds, 1),
            }).ToList(),
        };
    });

    // ---------- preparing ----------

    [OwnStep("Adds an entry to the list. Nothing starts by it; in a queue that runs, its job is held before anything moves until the user gives the go.")]
    [McpServerTool(Name = "add_to_queue", Title = "Add a setup's file to the queue", Destructive = false, OpenWorld = false)]
    [Description("Adds one of a setup's files to the end of a machine's queue. It runs with the setup's start options as they are when its turn comes. Starts nothing: start_queue does. In a queue that is running already its turn comes by itself, and the job then waits for the go before anything moves. A setup that takes its work origin from the head position can't be queued.")]
    public Task<CallToolResult> AddToQueue(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the setup's file, as get_setup lists it.")] long file,
        [Description("How often it runs, 1 to 999; each run waits for the go. A number outside is taken as the nearest of the two.")] int repeat = 1) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        var added = await Task.Run(() => queue.AddSetupFile(file, repeat));
        return Added(session, queue, added);
    });

    [OwnStep("Adds an entry with a copy of the file to the list. Nothing starts by it; in a queue that runs, its job is held before anything moves until the user gives the go.")]
    [McpServerTool(Name = "add_file_to_queue", Title = "Add a file from this computer to the queue", Destructive = false, OpenWorld = false)]
    [Description("Adds a G-code file from the computer TinkerCNC runs on to the end of a machine's queue, to run with a setup's start options. The queue keeps its own copy for these runs only and deletes it when they are done; the file itself and the setup's files stay as they are (keep_queue_entry makes the copy one of the setup's files). Starts nothing: start_queue does. In a queue that is running already its turn comes by itself, and the job then waits for the go before anything moves. At most 100 MB.")]
    public Task<CallToolResult> AddFileToQueue(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the setup whose start options it runs with.")] long setup,
        [Description("The file's full path on the computer TinkerCNC runs on.")] string path,
        [Description("What the file is called. Leave out to use the path's file name.")] string? name = null,
        [Description("How often it runs, 1 to 999; each run waits for the go. A number outside is taken as the nearest of the two.")] int repeat = 1,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        var file = files.Read(path, name);
        var added = await Task.Run(() => queue.AddCopy(setup, file.Name, file.Content, repeat));
        return Added(session, queue, added);
    });

    // The user's where a file goes with the entry: a copy that was queued for its runs only is kept nowhere else.
    // An entry of a setup's file is taken out without asking: the file stays, and it can be queued again.
    [UserStep]
    [McpServerTool(Name = "remove_queue_entry", Title = "Take an entry out of the queue", Destructive = true, OpenWorld = false)]
    [Description("Takes one entry out of a machine's queue with the runs it has left. The entry whose job is on the machine can't be taken out. An entry of a setup's file is taken out at once: the file stays in its setup. A copy that was queued for these runs only (copy_for_these_runs_only) is deleted with its entry and kept nowhere else; use keep_queue_entry first if it is still needed. What follows holds for an entry with such a copy." + UserStepAttribute.Note)]
    public Task<CallToolResult> RemoveQueueEntry(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        var item = Item(queue, entry);
        queue.EnsureCanRemove(entry);
        var step = McpTexts.Of("Did.QueueRemove", item.Label);
        if (item.Entry.IsQueuedCopy)
            await workspace.ConfirmAsync(step, stop, session.Address, forGood: true, wording: [McpTexts.Of("Ask.QueueRemoveCopy", item.FileName)]);
        else
            workspace.NothingToAsk();
        queue.Remove(entry);
        workspace.Did(step, session.Address, item.Entry.SetupId);
        return new { machine = session.Address, removed = entry, file = item.FileName, copy_deleted = item.Entry.IsQueuedCopy, entries = queue.Listed.Count };
    });

    [OwnStep("Changes the order of what waits; each job is held before anything moves until the user gives the go, which names the job.")]
    [McpServerTool(Name = "move_queue_entry", Title = "Move an entry in the queue", Destructive = false, OpenWorld = false)]
    [Description("Changes when a waiting entry runs: one place up (earlier) or down (later), or to a place in the list; the others keep their order. Give either direction or place. Only an entry that waits can be moved, not one that runs or failed. An entry that is there already, or that is asked past an end of the list, stays where it is and moved is false.")]
    public Task<CallToolResult> MoveQueueEntry(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry,
        [Description("up: one place earlier; down: one place later.")] QueueDirection? direction = null,
        [Description("The place to move it to, counted from 1 among the listed entries.")] int? place = null) => workspace.Run(() =>
    {
        var (session, queue) = Of(machine);
        var item = Item(queue, entry);
        if (direction is null == place is null) throw new LocalizedException(McpTexts.Of("Queue.MoveHow"));
        var moved = place is { } to ? queue.MoveTo(entry, to) : queue.Move(entry, direction == QueueDirection.Up ? -1 : 1);
        var now = queue.PlaceOf(item.Entry);
        if (moved) workspace.Did(McpTexts.Of("Did.QueueMove", item.Label, now), session.Address, item.Entry.SetupId);
        return new { machine = session.Address, entry, moved, place = now, order = queue.Listed.Select(i => i.Entry.Id).ToList() };
    });

    [OwnStep("Changes how many runs follow; each further run is held before anything moves until the user gives the go.")]
    [McpServerTool(Name = "set_queue_repeat", Title = "Set how often an entry runs", Destructive = false, OpenWorld = false)]
    [Description("Sets how often an entry of the queue runs, the runs already done included. Also for the entry on the machine: further runs follow it, each waiting for the go. It is at most 999 and never less than the runs done and the one on the machine; a number outside is taken as the nearest that fits, and the answer says which. A failed entry has to be retried first.")]
    public Task<CallToolResult> SetQueueRepeat(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry,
        [Description("How often it runs altogether, 1 to 999.")] int repeat) => workspace.Run(() =>
    {
        var (session, queue) = Of(machine);
        var before = Item(queue, entry);
        queue.SetRepeat(entry, repeat);
        var now = Item(queue, entry).Entry;
        if (now.Repeat != before.Entry.Repeat)
            workspace.Did(McpTexts.Of("Did.QueueRepeat", before.Label, now.Repeat), session.Address, now.SetupId);
        return new { machine = session.Address, entry, repeat = now.Repeat, done = now.Done };
    });

    [OwnStep("Lets a failed entry wait again. Nothing starts by it; its job is held before anything moves until the user gives the go.")]
    [McpServerTool(Name = "retry_queue_entry", Title = "Retry a failed entry", Destructive = false, OpenWorld = false)]
    [Description("Puts an entry that failed back among those that wait, for the whole file or beginning at one of its tool operations; begun at a later operation, that run probes nothing and keeps the work origin, since the piece has not moved. Starts nothing: a failure stopped the queue, and start_queue starts it again. list_queue says which operation was interrupted (interrupted_at_operation), get_queue_entry lists them all.")]
    public Task<CallToolResult> RetryQueueEntry(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry,
        [Description("The number of the operation to begin at, as get_queue_entry gives it. 0 or left out: the whole file from its beginning, also when a later operation was interrupted.")] int? from_operation = null) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        var item = Item(queue, entry);
        await queue.RetryAsync(entry, from_operation);
        var from = Item(queue, entry).Entry.RestartSegment;
        workspace.Did(from is { } operation
            ? McpTexts.Of("Did.QueueRetryFrom", item.Label, await OperationAsync(queue, entry, operation))
            : McpTexts.Of("Did.QueueRetry", item.Label), session.Address, item.Entry.SetupId);
        return new { machine = session.Address, entry, begins_at_operation = from ?? 0, queue_running = queue.Running };
    });

    [OwnStep("Adds the queued copy to its setup's files, where it can be deleted again; nothing on the machine changes.")]
    [McpServerTool(Name = "keep_queue_entry", Title = "Keep a queued file in its setup", Destructive = false, OpenWorld = false)]
    [Description("Makes a copy that was queued for its runs only (copy_for_these_runs_only) one of its setup's files, so it stays after the runs. The entry stays in the queue as it is. Not possible for an entry whose job is on the machine, nor for a file that belongs to no setup.")]
    public Task<CallToolResult> KeepQueueEntry(
        [Description("The machine, by address or name.")] string machine,
        [Description("The entry's id, as list_queue gives it.")] long entry) => workspace.Run(() =>
    {
        var (session, queue) = Of(machine);
        queue.KeepInSetup(entry);
        var item = Item(queue, entry);
        workspace.Did(McpTexts.Of("Did.QueueKeep", item.Label), session.Address, item.Entry.SetupId);
        return new { machine = session.Address, entry, setup = item.Entry.SetupId, file = item.Entry.FileId, name = item.FileName };
    });

    // ---------- the user's steps ----------

    [UserStep]
    [McpServerTool(Name = "clear_queue", Title = "Clear the queue", Destructive = true, OpenWorld = false)]
    [Description("Takes every entry out of a machine's queue and sets the count of the jobs done back to zero. Copies that were queued for their runs only are deleted with it; setups keep their files. Nothing brings the entries back. Not while the queue runs; a job that is on the machine all the same stays with its entry." + UserStepAttribute.Note)]
    public Task<CallToolResult> ClearQueue(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        Refuse(queue.WhyNotClear);
        var step = McpTexts.Of("Did.QueueClear");
        await AskAsync(step, session, () => ClearWording(queue), stop, forGood: true);
        var before = queue.Listed.Count;
        queue.Clear();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, removed = before - queue.Listed.Count, entries = queue.Listed.Count };
    });

    [UserStep]
    [McpServerTool(Name = "start_queue", Title = "Start the queue", Destructive = false, OpenWorld = false)]
    [Description("Starts a machine's queue: the waiting entries run one after the other. Each job is sent to the machine and then held before anything moves until it gets the go: the machine's button, Resume in the dashboard, or resume_queue. While the machine runs another job, the queue begins once that has finished. It answers at once; list_queue says how it goes on, also when the first job could not be started. A job that fails stops the queue." + UserStepAttribute.Note)]
    public Task<CallToolResult> StartQueue(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        Refuse(queue.WhyNotStart);
        var step = McpTexts.Of("Did.QueueStart");
        var beginsAt = workspace.Actor.Ai ? await FirstOperationAsync(queue) : null; // read for the question only
        await AskAsync(step, session, () => StartWording(queue, beginsAt), stop);
        var (jobs, first, later) = (QueueAnswers.JobsWaiting(queue), First(queue), queue.StartsAfterRunningJob);
        queue.Start();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, running = queue.Running, jobs, first = first?.Entry.Id, first_file = first?.FileName, after_running_job = later, each_job_waits_for_the_go = true };
    });

    [UserStep]
    [McpServerTool(Name = "resume_queue", Title = "Give the go to the queue's job", Destructive = false, OpenWorld = false)]
    [Description("Gives the go to the queued job that is held on the machine before anything moves: the machine then moves, probes where the job's options say so, and cuts. The piece has to be in place first: ask the user. It is for the one job that waits now; the next one waits again. Refused when no job waits for the go. A job that is paused or held later is not resumed with it (resume_job, resume_machine)." + UserStepAttribute.Note)]
    public Task<CallToolResult> ResumeQueue(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        Refuse(queue.WhyNotResume);
        var item = queue.CurrentItem ?? throw new QueueException(HostTexts.Of("Queue.EntryGone"));
        var step = McpTexts.Of("Did.QueueGo", item.Label);
        // The yes is for this run of this entry: the machine's button may have let it go meanwhile, and another job wait.
        var beginsAt = workspace.Actor.Ai && item.Entry.RestartSegment is { } operation ? await OperationAsync(queue, entry: item.Entry.Id, operation) : null;
        await AskAsync(step, session, () => GoWording(session, queue, item, beginsAt), stop, about: () => queue.Current is { } now ? (now.Id, now.Done, now.RestartSegment) : null);
        await queue.ResumeAsync();
        workspace.Did(step, session.Address, item.Entry.SetupId);
        return new { machine = session.Address, entry = item.Entry.Id, file = item.FileName, run = item.Entry.Done + 1, of = item.Entry.Repeat };
    });

    // The user's: the reset is followed by an unlock and a homing, so the head moves.
    [UserStep]
    [McpServerTool(Name = "stop_queue", Title = "Stop the queue", Destructive = false, OpenWorld = false)]
    [Description("Stops a machine's queue: nothing further starts, the running job is stopped (its entry is marked failed and can be retried), and the machine is reset, unlocked and homed, so the head moves across the whole machine. While the queue only waits for a job it did not start, that job goes on and the machine is left alone; so is a machine that is taking a file. To stop only the running job, without the reset and the homing, use stop_job: its entry fails, and the queue stops with it." + UserStepAttribute.Note)]
    public Task<CallToolResult> StopQueue(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var (session, queue) = Of(machine);
        Refuse(queue.WhyNotStop);
        var step = McpTexts.Of("Did.QueueStop");
        await AskAsync(step, session, () => [queue.AfterRunningJob ? McpTexts.Of("Ask.QueueStopAfter") : McpTexts.Of("Ask.QueueStop")], stop);
        Refuse(queue.WhyNotStop); // it may have ended while the user was asked
        var leftAlone = queue.AfterRunningJob || session.State != SessionState.Connected || session.Transferring;
        await queue.StopAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, running = queue.Running, machine_reset_and_homing = !leftAlone, job_still_on_machine = session.LiveStatus?.IsPlaying };
    });

    // ---------- the words of the questions ----------

    private static IReadOnlyList<Text> StartWording(JobQueue queue, Text? beginsAt) =>
    [
        McpTexts.Count("Ask.QueueStart", QueueAnswers.JobsWaiting(queue), First(queue)?.Label),
        .. beginsAt is null ? Array.Empty<Text>() : [McpTexts.Of("Ask.QueueBeginsAt", beginsAt)],
        McpTexts.Of("Ask.QueueGate"),
        .. queue.StartsAfterRunningJob ? [McpTexts.Of("Ask.QueueAfterRunning")] : Array.Empty<Text>(),
    ];

    private IReadOnlyList<Text> GoWording(MachineSession session, JobQueue queue, QueueItem item, Text? beginsAt)
    {
        var steps = trackers.Get(session).Timeline?.Preparation?.Preparation.Steps.Select(s => s.Label).ToList() ?? [];
        return
        [
            McpTexts.Of("Ask.QueueGo", item.Label, queue.JobsDone + 1, queue.JobsTotal),
            .. beginsAt is null ? Array.Empty<Text>() : [McpTexts.Of("Ask.QueueBeginsAt", beginsAt)],
            .. steps.Count == 0 ? Array.Empty<Text>() : [McpTexts.Of("Ask.QueueGoFirst", steps.Aggregate((all, next) => McpTexts.Of("Ask.QueueGoAnd", all, next)))],
        ];
    }

    private static IReadOnlyList<Text> ClearWording(JobQueue queue)
    {
        var gone = queue.Listed.Where(i => i.Entry.Id != queue.Current?.Id).ToList();
        var copies = gone.Count(i => i.Entry.IsQueuedCopy && !i.FileMissing);
        return
        [
            .. gone.Count == 0 ? Array.Empty<Text>() : [McpTexts.Count("Ask.QueueClear", gone.Count)],
            .. copies == 0 ? Array.Empty<Text>() : [McpTexts.Count("Ask.QueueClearCopies", copies)],
            .. queue.JobsDone == 0 ? Array.Empty<Text>() : [McpTexts.Of("Ask.QueueClearCount")],
        ];
    }

    /// <summary>
    /// Asks for the user's click and makes sure that the yes still fits: minutes can pass before it comes, and the
    /// queue goes on meanwhile. What was asked and what would happen now have to be the same.
    /// </summary>
    /// <param name="about">What has to be the same; without it, the wording itself.</param>
    private async Task AskAsync(Text step, MachineSession session, Func<IReadOnlyList<Text>> wording, CancellationToken stop, bool forGood = false, Func<object?>? about = null)
    {
        about ??= () => string.Join('\n', wording());
        var asked = about();
        await workspace.ConfirmAsync(step, stop, session.Address, forGood, wording());
        if (!Equals(asked, about()))
            throw new NotAllowedException($"\"{step}\" was not done: the queue changed while the user was asked, so their yes was for something else. Read the queue again (list_queue), then ask anew.");
    }

    // ---------- the queue and its entries ----------

    private (MachineSession Session, JobQueue Queue) Of(string machine)
    {
        var session = workspace.Machine(machine);
        return (session, queues.Get(session));
    }

    private static QueueItem Item(JobQueue queue, long entry) =>
        queue.Items.FirstOrDefault(i => i.Entry.Id == entry) ?? throw new QueueException(HostTexts.Of("Queue.EntryGone"));

    private static QueueItem? First(JobQueue queue) =>
        queue.Items.FirstOrDefault(i => i.Entry is { State: QueueEntryState.Pending, Remaining: > 0 });

    private object Added(MachineSession session, JobQueue queue, QueueEntry added)
    {
        var item = Item(queue, added.Id);
        var what = added.Repeat > 1 ? $"{item.FileName} × {added.Repeat}" : item.FileName;
        workspace.Did(McpTexts.Of("Did.QueueAdd", what), session.Address, added.SetupId);
        return new { machine = session.Address, entry = added.Id, file = item.FileName, setup = added.SetupId, repeat = added.Repeat, place = queue.PlaceOf(added), queue_running = queue.Running };
    }

    /// <summary>The operation the first job begins at, when it is not the beginning of its file.</summary>
    private static async Task<Text?> FirstOperationAsync(JobQueue queue) =>
        First(queue)?.Entry is { RestartSegment: { } operation } entry ? await OperationAsync(queue, entry.Id, operation) : null;

    /// <summary>A tool operation of an entry's file for people; its number when the file can't be read.</summary>
    private static async Task<Text> OperationAsync(JobQueue queue, long entry, int operation) =>
        (await queue.OperationsOfAsync(entry)).ElementAtOrDefault(operation) is { } segment ? segment.DisplayLabel : Text.Plain($"{operation}");

    private static void Refuse(Text? reason)
    {
        if (reason is not null) throw new QueueException(reason);
    }
}
