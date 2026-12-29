using TinkerCNC.GCode;
using TinkerCNC.Jobs;

namespace TinkerCNC.MCP;

/// <summary>What the tools of the job answer: the chosen program, its start, the run, and a job that was cut off.</summary>
public static class JobAnswers
{
    /// <summary>The machine, and what is chosen on it to start next: what a tool that loads or changes something answers.</summary>
    public static object Chosen(MachineSession session, JobControl control) => new
    {
        machine = session.Address,
        program = control.Program?.Source.FileName,
        begins_at_operation = control.StartSegment?.Index,
        resumes_at_line = control.Resuming?.Line,
        setup = control.Setup?.Id,
        options_differ_from_setup = control.Setup is null ? (bool?)null : control.SetupChanged,
        options = control.Options,
        why_not_start = WhyNotStart(control)?.ToString(),
    };

    /// <summary>The program chosen to start next; null when none is.</summary>
    public static object? Program(JobControl control, JobTracker tracker)
    {
        if (control.Program is not { } program) return null;
        var analysis = program.Analysis;
        return new
        {
            name = program.Source.FileName,
            from = program.Source.Describe().ToString(),
            machine_path = program.Source.MachinePath,
            is_uploaded_at_start = program.Source.NeedsUpload,
            bytes = program.Content.Length,
            lines = analysis.LineCount,
            cuts = Area(program.Bounds),
            work_offset = $"G{program.WorkOffset}",
            estimated_seconds = Math.Round(TimelineOf(program, tracker)?.TotalSeconds ?? analysis.Times.Total),
            operations = Operations(control.Operations),
            begins_at_operation = control.StartSegment?.Index,
            whole_file = control.StartSegment is null && control.Resuming is null ? null : control.WholeFileName,
            resumes = control.Resuming is not { } resuming ? null : new
            {
                line = resuming.Line,
                lines = resuming.LineCount,
                commands_before_the_program = control.ResumePreamble,
                measures_tool_again = control.ResumeMeasuresTool,
                follows_height_map = control.ResumeHeightMap is not null,
                ran_leveled = resuming.Leveled,
            },
        };
    }

    /// <summary>The setup the chosen program runs with; null without one.</summary>
    public static object? Setup(JobControl control) => control.Setup is not { } setup ? null : new
    {
        id = setup.Id,
        name = setup.Name,
        file = control.SetupFile?.Id,
        options_differ_from_setup = control.SetupChanged,
    };

    /// <summary>Whether the chosen program can start, and what the start would do.</summary>
    public static object? Start(JobControl control)
    {
        if (control.Program is null) return null;
        var (plan, _) = PlanOf(control);
        var why = WhyNotStart(control);
        return new
        {
            possible = why is null,
            why_not = why?.ToString(),
            steps = JobStartSteps.Of(control, plan).Select(step => step.ToString()).ToList(),
            commands = plan?.Commands,
        };
    }

    /// <summary>The program the machine runs now; null when none does.</summary>
    public static object? Run(MachineSession session, JobControl control, JobTracker tracker, JobQueue queue)
    {
        if (!tracker.IsPlaying) return null;
        var timeline = tracker.Timeline;
        var position = tracker.Position;
        var next = tracker.Schedule(DateTime.UtcNow)?.Next;
        return new
        {
            state = session.LiveStatus?.State,
            program = tracker.File?.FileName,
            path = tracker.File?.Path,
            program_problem = tracker.Error?.ToString(),
            before_first_line = tracker.Preparing,
            line = tracker.Preparing ? null : tracker.CurrentLine,
            lines = timeline?.Analysis.LineCount,
            percent = timeline is not null && position is not null ? Math.Round(timeline.Fraction(position) * 100, 1) : tracker.Progress?.Percent,
            elapsed_seconds = tracker.Progress?.ElapsedSeconds,
            remaining_seconds = position is null ? (double?)null : Math.Round(position.RemainingSeconds),
            feed_override_percent = tracker.FeedOverridePercent,
            operation = position?.Line is { } line && timeline?.Analysis.SegmentAt(line) is { } segment ? Operation(segment) : null,
            next_tool_change = next is null ? null : new
            {
                operation = next.Operation.Segment.Index,
                tool = next.Operation.Segment.ToolNumber,
                in_seconds = next.InSeconds is { } seconds ? Math.Round(seconds) : (double?)null,
            },
            waits_for_tool = ManualToolChange.IsWaiting(session.LiveStatus) ? session.LiveStatus?.Tool?.Target : null,
            waits_for_go = queue.WaitingForGo ? queue.CurrentItem?.Label : null,
            started_by_queue = queue.Current is not null,
            timelapse = control.Timelapse.Recording,
            can_pause = control.CanPause,
            can_resume = control.CanResume,
            can_stop = control.CanStop,
        };
    }

    /// <summary>The job that did not run to its end and can be resumed; null when there is none, and while a job runs.</summary>
    public static object? Lost(JobRecovery recovery, JobTracker tracker) =>
        tracker.IsPlaying || recovery.Snapshot is not { } stopped ? null : new
        {
            program = stopped.FileName,
            line = stopped.Line,
            lines = stopped.LineCount,
            percent = Math.Round(stopped.Fraction * 100, 1),
            seen = stopped.RecordedUtc,
            ran_leveled = stopped.Leveled,
            program_is_kept = recovery.SnapshotProgram is not null,
        };

    /// <summary>The job that ended last; null before one ended.</summary>
    public static object? Last(JobTracker tracker) => tracker.LastRun is not { } run ? null : new
    {
        program = run.FileName,
        ended = run.EndedUtc,
        ended_early = run.EndedEarly,
        alarm = run.Alarm,
        last_line = run.LastLine,
        interrupted_operation = run.Interrupted?.Index,
        can_be_loaded = run.Analysis is not null,
    };

    /// <summary>The first reason the job can't start: the machine or the card is not ready, or the options don't fit.</summary>
    public static Text? WhyNotStart(JobControl control) => control.WhyNotStart ?? PlanOf(control).Problem;

    /// <summary>What a start would send now, or why the options don't fit the program or the machine.</summary>
    public static (JobStartPlan? Plan, Text? Problem) PlanOf(JobControl control)
    {
        try
        {
            return (control.Plan(), null);
        }
        catch (JobStartException ex)
        {
            return (null, ex.Text);
        }
    }

    /// <summary>The chosen program with measured times and its probing; null while another one is shown (a job that runs).</summary>
    public static JobTimeline? TimelineOf(SelectedProgram program, JobTracker tracker) =>
        tracker.Timeline is { } timeline && ReferenceEquals(timeline.Analysis, program.Analysis) ? timeline : null;

    private static List<object> Operations(IReadOnlyList<ToolSegment> operations) => operations.Select(Operation).ToList();

    private static object Operation(ToolSegment operation) => new
    {
        index = operation.Index,
        tool = operation.ToolNumber,
        tool_name = operation.Tool?.Name,
        first_line = operation.StartLine,
        last_line = operation.EndLine,
        estimated_seconds = Math.Round(operation.Seconds),
    };

    private static object? Area(ToolpathBounds? bounds) => bounds is null ? null : new
    {
        x = new { min = Mm(bounds.MinX), max = Mm(bounds.MaxX) },
        y = new { min = Mm(bounds.MinY), max = Mm(bounds.MaxY) },
        z = new { min = Mm(bounds.MinZ), max = Mm(bounds.MaxZ) },
    };

    private static double Mm(double value) => Math.Round(value, 3);
}
