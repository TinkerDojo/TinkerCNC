using System.Collections.Concurrent;
using TinkerCNC.Video;

namespace TinkerCNC.Host;

/// <summary>
/// One time-lapse player per machine host. The machine only allows one preview
/// viewer at a time, so the server holds the channel and all browser tabs share it through
/// the MJPEG endpoint.
/// </summary>
public sealed class TimelapseService : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, TimelapsePlayer> _players = new(StringComparer.OrdinalIgnoreCase);
    private readonly FrameHub _hub;

    public TimelapseService(FrameHub hub) => _hub = hub;

    public static string SourceIdFor(string host) => "timelapse-" + host;

    public TimelapsePlayer Get(string host) => _players.GetOrAdd(host, h =>
    {
        var p = new TimelapsePlayer(h);
        p.FrameReceived += frame => _hub.Publish(SourceIdFor(h), frame);
        return p;
    });

    /// <summary>A recording is being opened or plays: another one is opened only once this one is paused, over or closed.</summary>
    public static bool IsPlaying(TimelapseState state) =>
        state is TimelapseState.Connecting or TimelapseState.Opening or TimelapseState.Playing;

    /// <summary>Opens a recording stored on the machine; it plays as soon as the machine has answered.</summary>
    public Task OpenAsync(string host, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new LocalizedException(HostTexts.Of("Timelapse.NoPath"));
        var player = Get(host);
        if (IsPlaying(player.State)) throw new LocalizedException(HostTexts.Of("Timelapse.Playing"));
        return player.OpenAsync(path.Trim());
    }

    /// <summary>Pauses the recording that plays.</summary>
    public Task PauseAsync(string host) => In(TimelapseState.Playing, host, HostTexts.Of("Timelapse.NotPlaying")).PauseAsync();

    /// <summary>Lets a paused recording go on.</summary>
    public Task ResumeAsync(string host) => In(TimelapseState.Paused, host, HostTexts.Of("Timelapse.NotPaused")).ResumeAsync();

    // The player itself takes these in any state and would then say it is in one it is not (paused, after the end).
    private TimelapsePlayer In(TimelapseState needed, string host, Text otherwise)
    {
        var player = Get(host);
        return player.State == needed ? player : throw new LocalizedException(otherwise);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _players.Values) await p.DisposeAsync();
    }
}
