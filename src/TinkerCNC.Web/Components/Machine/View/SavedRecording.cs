using System.Globalization;
using System.Text.RegularExpressions;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Machine.View;

/// <summary>What a file in the recordings folder is, and how the list shows it.</summary>
/// <param name="Icon">Name of its icon (<see cref="Shared.AppIcons.Named"/>).</param>
/// <param name="Playable">Whether a browser opens it; raw frames of early versions can only be downloaded.</param>
public sealed record RecordingKind(Text Name, string Icon, bool IsVideo, bool Playable);

/// <summary>One recording or snapshot of the camera, as the recordings folder of <c>RecordingStore</c> holds it.</summary>
/// <param name="Title">What it shows: the program of a time-lapse, otherwise the machine.</param>
public sealed partial record SavedRecording(string File, string Title, RecordingKind Kind, DateTime Taken, long Bytes)
{
    private const string TimelapseMark = "_timelapse";

    private static readonly RecordingKind Timelapse = new(Texts.Of("Machine.Recordings.Kind.Timelapse"), "film", true, true);
    private static readonly RecordingKind Video = new(Texts.Of("Machine.Recordings.Kind.Video"), "camera", true, true);
    private static readonly RecordingKind RawVideo = Video with { Playable = false };
    private static readonly RecordingKind Snapshot = new(Texts.Of("Machine.Recordings.Kind.Snapshot"), "snapshot", false, true);

    // A recording that still runs ends in .part and is not among them.
    private static readonly IReadOnlyDictionary<string, RecordingKind> Kinds = new Dictionary<string, RecordingKind>(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = Video,
        [".mjpeg"] = RawVideo,
        [".jpg"] = Snapshot,
        [".png"] = Snapshot,
        [".bmp"] = Snapshot,
    };

    /// <summary>Where the dashboard serves it.</summary>
    public string Url => "recordings/" + Uri.EscapeDataString(File);

    /// <summary>Everything in the folder, newest first; nothing while the folder does not exist yet.</summary>
    public static IReadOnlyList<SavedRecording> In(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles().Where(f => Kinds.ContainsKey(f.Extension)).Select(Of)
                .OrderByDescending(r => r.Taken).ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    // RecordingStore names its files "<label>_<date>_<time>"; JobTimelapse ends the label with the mark above.
    private static SavedRecording Of(FileInfo file)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        var kind = Kinds[file.Extension];
        var taken = file.LastWriteTime;
        if (Stamped().Match(name) is { Success: true } stamped
            && DateTime.TryParseExact(stamped.Groups["at"].Value, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            (name, taken) = (stamped.Groups["label"].Value, at);
        if (kind.IsVideo && name.EndsWith(TimelapseMark, StringComparison.Ordinal))
            (name, kind) = (name[..^TimelapseMark.Length], Timelapse);
        return new SavedRecording(file.Name, name.Replace('_', ' '), kind, taken, file.Length);
    }

    [GeneratedRegex(@"^(?<label>.+)_(?<at>\d{8}_\d{6})(_\d+)*$")]
    private static partial Regex Stamped();
}
