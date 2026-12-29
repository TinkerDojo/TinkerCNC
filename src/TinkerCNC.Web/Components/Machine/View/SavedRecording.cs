using TinkerCNC.Host;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;

namespace TinkerCNC.Web.Components.Machine.View;

/// <summary>What a file in the recordings folder is, and how the list shows it.</summary>
/// <param name="Icon">Name of its icon (<see cref="Shared.AppIcons.Named"/>).</param>
/// <param name="Playable">Whether a browser opens it; raw frames of early versions can only be downloaded.</param>
public sealed record RecordingKind(Text Name, string Icon, bool IsVideo, bool Playable);

/// <summary>One recording or snapshot of the camera, as the list shows what <see cref="RecordingStore"/> keeps.</summary>
/// <param name="Title">What it shows: the program of a time-lapse, otherwise the machine.</param>
public sealed record SavedRecording(string File, string Title, RecordingKind Kind, DateTime Taken, long Bytes)
{
    private static readonly IReadOnlyDictionary<RecordingType, RecordingKind> Kinds = new Dictionary<RecordingType, RecordingKind>
    {
        [RecordingType.Timelapse] = new(Texts.Of("Machine.Recordings.Kind.Timelapse"), "film", true, true),
        [RecordingType.Video] = new(Texts.Of("Machine.Recordings.Kind.Video"), "camera", true, true),
        [RecordingType.Snapshot] = new(Texts.Of("Machine.Recordings.Kind.Snapshot"), "snapshot", false, true),
    };

    /// <summary>Where the dashboard serves it.</summary>
    public string Url => "recordings/" + Uri.EscapeDataString(File);

    /// <summary>Everything that is kept, newest first.</summary>
    public static IReadOnlyList<SavedRecording> In(RecordingStore store) =>
        store.List().Select(r => new SavedRecording(r.File, r.Title, Kinds[r.Type] with { Playable = r.Playable }, r.Taken, r.Bytes)).ToList();
}
