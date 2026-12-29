using TinkerCNC.Queue;

namespace TinkerCNC.MCP;

/// <summary>What the tools of the queue answer in the same form.</summary>
internal static class QueueAnswers
{
    // The state of the queue in a word; the first rule that applies.
    private static readonly (Func<JobQueue, bool> Applies, string State)[] States =
    [
        (q => q.WaitingForGo, "waiting_for_the_go"),
        (q => q.AfterRunningJob, "waiting_for_the_running_job"),
        (q => q.Current is not null, "running_a_job"),
        (q => q.Running, "starting_a_job"),
        (q => q.Error is not null, "stopped"),
        (q => q.Listed.Count > 0, "ready"),
        (_ => true, "empty"),
    ];

    // What it waits for, where it waits; the first rule that applies.
    private static readonly (Func<JobQueue, bool> Applies, string Why)[] Waits =
    [
        (q => q.WaitingForGo, "The job is held on the machine before anything moves. It goes on with the go: the user presses the machine's button or Resume in the dashboard, or allows resume_queue."),
        (q => q.AfterRunningJob, "The machine runs a job the queue did not start. The queue goes on once it has finished, and stops if it does not finish."),
    ];

    /// <summary>The queue as a whole: what it does, what it is at, and its entries in order.</summary>
    public static object Queue(MachineSession session, JobQueue queue)
    {
        var listed = queue.Listed;
        return new
        {
            machine = session.Address,
            state = States.First(s => s.Applies(queue)).State,
            running = queue.Running,
            at = queue.CurrentItem is { } current ? new { entry = current.Entry.Id, file = current.FileName, run = current.Entry.Done + 1, of = current.Entry.Repeat } : null,
            waits_for_the_go = queue.WaitingForGo,
            waits_because = Waits.FirstOrDefault(w => w.Applies(queue)).Why,
            stopped_because = queue.Error?.ToString(),
            jobs = new { total = queue.JobsTotal, done = queue.JobsDone, waiting = JobsWaiting(queue) },
            entries_done = queue.Items.Count - listed.Count,
            entries = listed.Select(item => Entry(queue, item)).ToList(),
        };
    }

    /// <summary>One entry: what runs, how often, and what became of it.</summary>
    public static object Entry(JobQueue queue, QueueItem item)
    {
        var entry = item.Entry;
        var failed = entry.State == QueueEntryState.Failed;
        return new
        {
            id = entry.Id,
            place = queue.PlaceOf(entry) is > 0 and var place ? place : (int?)null,
            file = item.FileName,
            file_id = entry.FileId,
            file_missing = item.FileMissing && entry.State != QueueEntryState.Done ? true : (bool?)null,
            copy_for_these_runs_only = entry.IsQueuedCopy ? true : (bool?)null,
            setup = entry.SetupId,
            setup_name = item.SetupName,
            state = entry.State,
            repeat = entry.Repeat,
            done = entry.Done,
            error = item.Error?.ToString(),
            interrupted_at_operation = failed ? entry.RestartSegment : null,
            begins_at_operation = failed ? null : entry.RestartSegment,
        };
    }

    /// <summary>The runs that would follow a start.</summary>
    public static int JobsWaiting(JobQueue queue) =>
        queue.Items.Where(i => i.Entry.State == QueueEntryState.Pending).Sum(i => i.Entry.Remaining);
}
