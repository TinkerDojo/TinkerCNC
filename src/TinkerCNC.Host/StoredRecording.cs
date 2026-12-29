using System.Globalization;
using System.Text.RegularExpressions;

namespace TinkerCNC.Host;

/// <summary>What a file in the recordings folder is.</summary>
public enum RecordingType
{
    Video,

    /// <summary>A job's time-lapse (<see cref="JobTimelapse"/>).</summary>
    Timelapse,

    Snapshot,
}

/// <summary>One recording or snapshot of a camera, as <see cref="RecordingStore"/> keeps it.</summary>
/// <param name="File">The name of its file in the recordings folder.</param>
/// <param name="Title">What it shows: the program of a time-lapse, otherwise the machine.</param>
/// <param name="Taken">When, in the local time of this computer.</param>
public sealed partial record StoredRecording(string File, string Title, RecordingType Type, DateTime Taken, long Bytes)
{
    private const string TimelapseMark = "_timelapse";

    // A recording that still runs ends in .part and is not among them.
    private static readonly IReadOnlyDictionary<string, RecordingType> Types = new Dictionary<string, RecordingType>(StringComparer.OrdinalIgnoreCase)
    {
        ["." + RecordingStore.VideoExtension] = RecordingType.Video,
        ["." + RecordingStore.LegacyVideoExtension] = RecordingType.Video,
        [".jpg"] = RecordingType.Snapshot,
        [".png"] = RecordingType.Snapshot,
        [".bmp"] = RecordingType.Snapshot,
    };

    /// <summary>Whether a browser opens it; raw frames of early versions can only be downloaded.</summary>
    public bool Playable => !File.EndsWith("." + RecordingStore.LegacyVideoExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Everything in the folder, newest first; nothing while the folder does not exist yet.</summary>
    internal static IReadOnlyList<StoredRecording> In(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles().Where(f => Types.ContainsKey(f.Extension)).Select(Of)
                .OrderByDescending(r => r.Taken).ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    // RecordingStore names its files "<label>_<date>_<time>"; JobTimelapse ends the label with the mark above.
    private static StoredRecording Of(FileInfo file)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        var type = Types[file.Extension];
        var taken = file.LastWriteTime;
        if (Stamped().Match(name) is { Success: true } stamped
            && DateTime.TryParseExact(stamped.Groups["at"].Value, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            (name, taken) = (stamped.Groups["label"].Value, at);
        if (type == RecordingType.Video && name.EndsWith(TimelapseMark, StringComparison.Ordinal))
            (name, type) = (name[..^TimelapseMark.Length], RecordingType.Timelapse);
        return new StoredRecording(file.Name, name.Replace('_', ' '), type, taken, file.Length);
    }

    [GeneratedRegex(@"^(?<label>.+)_(?<at>\d{8}_\d{6})(_\d+)*$")]
    private static partial Regex Stamped();
}
