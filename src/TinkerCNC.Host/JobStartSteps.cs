using System.Globalization;
using TinkerCNC.Jobs;
using TinkerCNC.Recovery;

namespace TinkerCNC.Host;

/// <summary>
/// What happens when the chosen program is started with the options as they are, in plain words: the start panel of
/// the dashboard lists it, and the question the user answers when an AI wants to start the job says it with the same
/// words.
/// </summary>
public static class JobStartSteps
{
    /// <summary>Every step in the order it happens; none without a program.</summary>
    /// <param name="plan">The plan of the start; null while the options don't fit the program or the machine.</param>
    public static IEnumerable<Text> Of(JobControl control, JobStartPlan? plan)
    {
        if (control.Program is not { } program) yield break;
        var options = control.Options;
        if (program.Source.NeedsUpload) yield return HostTexts.Of("Start.Step.Upload", program.Source.FileName, program.Source.MachinePath);
        if (Modes(control) is { } modes) yield return modes;
        if (options.WorkOrigin is WorkOriginChoice.BedCorner or WorkOriginChoice.HeadPosition)
            yield return HostTexts.Of("Start.Step.WorkOrigin", WorkOrigins.For(options.WorkOrigin).Describe(options));
        foreach (var step in plan?.Preparation?.Steps ?? []) yield return step.Label;
        yield return Run(program);
        if (options.Timelapse) yield return Timelapse;
    }

    /// <summary>The machine's own job options that are switched on and off; null while the machine's are not known.</summary>
    public static Text? Modes(JobControl control)
    {
        var on = control.Modes.Where(control.Options.IsOn).Select(m => m.Name).ToList();
        var off = control.Modes.Where(m => !control.Options.IsOn(m)).Select(m => m.Name).ToList();
        if (on.Count + off.Count == 0) return null;
        return on.Count == 0 ? HostTexts.Of("Start.Step.ModesAllOff", TextList.Of(off))
            : off.Count == 0 ? HostTexts.Of("Start.Step.ModesOn", TextList.Of(on))
            : HostTexts.Of("Start.Step.ModesOnAndOff", TextList.Of(on), TextList.Of(off));
    }

    /// <summary>The program resumes a job that was cut off, and where.</summary>
    public static Text ResumesAt(JobSnapshot stopped) => HostTexts.Of("Resume.At", stopped.Line, stopped.LineCount);

    /// <summary>What has to be done before such a resume.</summary>
    public static Text HomeFirst => HostTexts.Of("Resume.HomeFirst");

    /// <summary>The program itself: how many operations, with how many tools.</summary>
    public static Text Run(SelectedProgram program) => HostTexts.Of("Start.Step.Run", program.Source.FileName,
        HostTexts.Count("Start.Step.Operations", program.Analysis.Segments.Count),
        HostTexts.Count("Start.Step.Tools", program.Analysis.Segments.Select(s => s.ToolNumber).Distinct().Count()));

    public static Text Timelapse => HostTexts.Of("Start.Step.Timelapse", JobTimelapse.Interval.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture),
        JobTimelapse.SpeedUp.ToString("0", CultureInfo.InvariantCulture));
}
