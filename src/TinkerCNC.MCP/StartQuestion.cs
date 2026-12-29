using System.Globalization;
using TinkerCNC.Jobs;

namespace TinkerCNC.MCP;

/// <summary>
/// What the user reads before they let an AI start the job: what the machine will do with the program and the options
/// as they are. It is made from the same plan the start itself sends (<see cref="JobControl.Plan"/>), and where the
/// start panel of the dashboard says it already, with the same words (<see cref="JobStartSteps"/>).
/// </summary>
public static class StartQuestion
{
    /// <param name="waiting">Entries of the queue that follow the job.</param>
    public static IReadOnlyList<Text> Lines(JobControl control, JobTracker tracker, JobStartPlan plan, int waiting) =>
        control.Program is not { } program ? [] :
        [
            McpTexts.Of("Ask.Start.Now"),
            .. WhereItBegins(control),
            .. Zero(control, program),
            .. plan.Preparation is { } preparation ? [McpTexts.Of("Ask.Start.Before", TextList.Of(preparation.Steps.Select(s => s.Label)))] : Array.Empty<Text>(),
            .. ProbePoint(control.Options, program),
            Tools(program),
            .. program.Bounds is { } cut
                ? [McpTexts.Of("Ask.Start.Area", Mm(cut.MinX), Mm(cut.MaxX), Mm(cut.MinY), Mm(cut.MaxY), Mm(cut.MinZ))] : Array.Empty<Text>(),
            .. JobStartSteps.Modes(control) is { } modes ? [modes] : Array.Empty<Text>(),
            .. control.Options.Timelapse ? [JobStartSteps.Timelapse] : Array.Empty<Text>(),
            McpTexts.Of("Ask.Start.Time",
                TimeFormat.Duration(JobAnswers.TimelineOf(program, tracker)?.TotalSeconds ?? program.Analysis.Times.Total)),
            .. waiting > 0 ? [McpTexts.Count("Ask.Start.QueueFollows", waiting)] : Array.Empty<Text>(),
        ];

    /// <summary>A resume, or a start from a later operation: where the program begins, and what it goes without.</summary>
    private static IEnumerable<Text> WhereItBegins(JobControl control)
    {
        if (control.Resuming is { } resuming)
        {
            yield return JobStartSteps.ResumesAt(resuming);
            yield return JobStartSteps.HomeFirst;
            if (resuming.Leveled && control.ResumeHeightMap is null) yield return McpTexts.Of("Ask.Start.NoHeightMap");
        }
        else if (control.StartSegment is { } operation)
        {
            yield return McpTexts.Of("Ask.Start.From", operation.DisplayLabel);
            if (control.RestartDroppedLeveling && !control.Options.Leveling) yield return McpTexts.Of("Ask.Start.NoHeightMap");
        }
    }

    // A resume restores the zero the stopped job had by itself.
    private static IEnumerable<Text> Zero(JobControl control, SelectedProgram program)
    {
        if (control.Resuming is not null) yield break;
        yield return McpTexts.Of("Ask.Start.Origin", WorkOrigins.For(control.Options.WorkOrigin).Describe(control.Options));
        if (!control.Options.ProbesWorkZ) yield return McpTexts.Of("Ask.Start.KeepsZ");
    }

    private static IEnumerable<Text> ProbePoint(JobStartOptions options, SelectedProgram program)
    {
        if (!options.ZProbe || program.Bounds is not { } area) yield break;
        var (x, y) = options.ZProbePoint(area);
        yield return options.ZProbeWithin(area)
            ? McpTexts.Of("Ask.Start.ProbeAt", Mm(x), Mm(y))
            : McpTexts.Of("Ask.Start.ProbeOutside", Mm(x), Mm(y));
    }

    private static Text Tools(SelectedProgram program)
    {
        var tools = program.Analysis.Segments.Where(s => s.ToolNumber is not null).DistinctBy(s => s.ToolNumber).Select(s => s.DisplayLabel).ToList();
        return tools.Count == 0 ? McpTexts.Of("Ask.Start.NoTools") : McpTexts.Of("Ask.Start.Tools", TextList.Of(tools));
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
