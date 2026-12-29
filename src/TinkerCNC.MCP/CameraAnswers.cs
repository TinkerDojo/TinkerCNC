using TinkerCNC.Host.Notifications;
using TinkerCNC.Video;

namespace TinkerCNC.MCP;

/// <summary>What the tools of the camera, the recordings and the notifications answer.</summary>
public static class CameraAnswers
{
    /// <summary>What a machine's camera is doing.</summary>
    public static object Camera(MachineSession session, CameraFeed feed, JobTimelapse timelapse)
    {
        var live = feed is { Running: true, Connected: true };
        return new
        {
            machine = session.Address,
            name = session.Name,
            running = feed.Running,
            connected = feed.Connected,
            frames_per_second = live ? Math.Round(feed.Fps, 1) : (double?)null,
            last_picture = feed.Running ? feed.LastFrameUtc : null,
            problem = feed.LastError?.ToString(),
            recording = feed.RecordingPath is not { } path ? null : new
            {
                file = Path.GetFileName(path),
                since = feed.RecordingStartedUtc,
                seconds = feed.RecordingStartedUtc is { } since ? Math.Round((DateTime.UtcNow - since).TotalSeconds) : (double?)null,
                frames = feed.RecordedFrames,
                timelapse = feed.IsTimelapse,
            },
            job_timelapse = new
            {
                recording = timelapse.Recording,
                last_file = Path.GetFileName(timelapse.LastPath),
                problem = timelapse.Error?.ToString(),
            },
        };
    }

    /// <summary>What a picture of the camera shows, beside the picture.</summary>
    public static object Picture(MachineSession session, CameraFeed feed, byte[] frame) => new
    {
        machine = session.Address,
        name = session.Name,
        taken = feed.LastFrameUtc,
        age_seconds = feed.LastFrameUtc is { } at ? Math.Round((DateTime.UtcNow - at).TotalSeconds, 1) : (double?)null,
        camera_connected = feed.Connected,
        size_bytes = frame.Length,
    };

    /// <summary>A file of the recordings folder, by the name the dashboard serves it under.</summary>
    public static object Recording(StoredRecording recording)
    {
        var timelapse = recording.Type == RecordingType.Timelapse;
        return new
        {
            file = recording.File,
            kind = recording.Type,
            machine = timelapse ? null : recording.Title,
            program = timelapse ? recording.Title : null,
            taken = recording.Taken.ToUniversalTime(),
            size_bytes = recording.Bytes,
            link = "/recordings/" + Uri.EscapeDataString(recording.File),
        };
    }

    /// <summary>A recording stored on the machine, as it is being played.</summary>
    public static object Player(MachineSession session, TimelapsePlayer player) => new
    {
        machine = session.Address,
        name = session.Name,
        state = player.State,
        path = player.FilePath,
        frame = player.Info is { } at ? Math.Max(0, player.CurrentFrame - at.FirstFrameIndex) : (int?)null,
        frames = player.Info?.TotalFrames,
        position = player.Info is null ? (double?)null : Math.Round(player.Progress, 3),
        seconds = player.Info is { DurationMs: > 0 } info ? Math.Round(info.DurationMs / 1000, 1) : (double?)null,
        width = player.Info?.Width,
        height = player.Info?.Height,
        problem = player.LastError?.ToString(),
    };

    /// <summary>What a machine reported or waits for, with its answers by the number <c>answer_notification</c> takes.</summary>
    public static object Notification(MachineSession session, IMachineNotification notification) => new
    {
        machine = session.Address,
        machine_name = session.Name,
        id = notification.Id.ToString("N"),
        kind = notification.Kind,
        title = notification.Title.ToString(),
        message = notification.Message.ToString(),
        raised = notification.RaisedUtc,
        open = notification.IsOpen,
        resolution = notification.Resolution?.ToString(),
        resolved = notification.ResolvedUtc,
        actions = notification.IsOpen ? notification.Actions.Select((a, i) => new { action = i + 1, label = a.Label.ToString() }).ToList() : null,
    };
}
