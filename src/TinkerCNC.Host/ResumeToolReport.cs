using System.Globalization;
using TinkerCNC.Host.Notifications;
using TinkerCNC.Recovery;

namespace TinkerCNC.Host;

/// <summary>
/// Says what a resume found when it measured its tool again (<see cref="JobControl.ResumeToolMeasuredByLine"/>):
/// once the copy has played past the measurement, the length offset the machine reports is compared with the one the
/// job stopped with (<see cref="ToolRemeasurement"/>), written to the log and raised as a notification, one that wants
/// attention when the change is large.
/// </summary>
public sealed class ResumeToolReport : IDisposable
{
    private readonly MachineSession _session;
    private readonly JobTracker _tracker;
    private readonly JobControl _control;
    private readonly MachineNotifications _notifications;
    private bool _wasPlaying;
    private (ToolLength? Before, int ByLine)? _pending; // the running resume measures its tool by that line

    public ResumeToolReport(MachineSession session, JobTracker tracker, JobControl control, MachineNotifications notifications)
    {
        (_session, _tracker, _control, _notifications) = (session, tracker, control, notifications);
        _session.Changed += OnSessionChanged;
    }

    public void Dispose() => _session.Changed -= OnSessionChanged;

    private void OnSessionChanged()
    {
        var playing = _session.State == SessionState.Connected && _tracker.IsPlaying;
        if (playing && !_wasPlaying)
            _pending = _control.Resuming is { } resuming && _control.ResumeToolMeasuredByLine is { } line ? (resuming.Tool, line) : null;
        if (!playing) _pending = null;
        _wasPlaying = playing;
        if (_pending is { } pending && !_tracker.Preparing && _tracker.CurrentLine >= pending.ByLine && _session.Status?.ToolLength is { } now)
        {
            _pending = null;
            Report(new ToolRemeasurement(pending.Before, now));
        }
    }

    private void Report(ToolRemeasurement measured)
    {
        var (after, before) = (measured.After, measured.Before);
        _session.Note(FormattableString.Invariant(
            $"Resume: T{after.Tool} measured again: length offset {after.OffsetMm:0.000} mm (when the job stopped: {(before is null ? "not known" : $"T{before.Tool} {before.OffsetMm:0.000} mm")})"));
        var message = Message(measured);
        _notifications.Raise(measured.IsLarge
            ? new MessageNotification(HostTexts.Of("Notice.ToolMeasured.LargeTitle"), message, "action", "alert")
            : new MessageNotification(HostTexts.Of("Notice.ToolMeasured.Title"), message, "info", "check"));
    }

    private static Text Message(ToolRemeasurement measured)
    {
        var (after, before) = (measured.After, measured.Before);
        if (measured.Change is not { } change || before is null)
            return HostTexts.Of("Notice.ToolMeasured.NotComparedMessage", after.Tool, Mm(after.OffsetMm));
        object[] values = [after.Tool, Mm(after.OffsetMm), Mm(before.OffsetMm), Signed(change)];
        return measured.IsLarge ? HostTexts.Of("Notice.ToolMeasured.LargeMessage", values) : HostTexts.Of("Notice.ToolMeasured.Message", values);
    }

    private static string Mm(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);

    private static string Signed(double value) => value.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture);
}
