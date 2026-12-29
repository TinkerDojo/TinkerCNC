using TinkerCNC.Host.Notifications;

namespace TinkerCNC.MCP;

/// <summary>What several tools answer in the same form, so an AI reads one shape for one thing.</summary>
public static class Answers
{
    /// <summary>Who is here and what each is doing.</summary>
    public static object Presence(Workspace workspace)
    {
        var here = workspace.Presence.Participants;
        var me = workspace.Actor;
        return new
        {
            you = me.Ai ? me.Name : null,
            dashboards_open = workspace.Presence.Windows,
            user_can_be_asked = workspace.Presence.Windows > 0,
            participants = here.Select(p => new
            {
                id = p.Id,
                name = p.Ai ? p.Name : "the user",
                ai = p.Ai,
                doing = p.Doing?.Text.ToString(),
                machine = p.Doing?.Machine,
                setup = p.Doing?.Setup,
                since = p.Since,
                seen = p.Seen,
            }).ToList(),
        };
    }

    /// <summary>What happened lately, for an AI that starts or lost track.</summary>
    public static object Recent(Workspace workspace, int count) => workspace.Log.Last(count).Select(h => new
    {
        at = h.At,
        by = h.ActorId == Actor.User.Id ? "the user" : h.By,
        what = h.What.ToString(),
        machine = h.Machine,
    }).ToList();

    /// <summary>A machine as the list of machines names it: where it is and whether it can be reached.</summary>
    public static object Listed(MachineEntry entry, MachineSession? session) => new
    {
        name = entry.Name,
        address = entry.Address,
        online = entry.Online,
        busy_elsewhere = entry.Online && entry.Busy && session?.State != SessionState.Connected ? true : (bool?)null,
        added_by_hand = entry.Manual,
        connection = Connection(session),
        state = session?.LiveStatus?.State,
    };

    /// <summary>How the app is connected to a machine: connected, connecting, failed, or disconnected.</summary>
    public static string Connection(MachineSession? session) =>
        JsonNamingPolicyName((session?.State ?? SessionState.Disconnected).ToString());

    /// <summary>What a machine is doing right now, as it reports it.</summary>
    public static object Status(MachineSession session, NotificationCenter notifications)
    {
        var status = session.LiveStatus;
        var travel = session.Limits.Travel;
        return new
        {
            name = session.Name,
            address = session.Address,
            connection = Connection(session),
            connection_problem = session.State == SessionState.Failed ? session.Error?.ToString() : null,
            state = status?.State,
            free_to_move = status is null ? (bool?)null : MachineSession.IsFree(status),
            alarm = MachineSession.IsAlarm(status) ? session.AlarmText.ToString() : null,
            machine_position = Axes(status?.MachinePosition),
            work_position = Axes(status?.WorkPosition),
            tool = status?.Tool is { } tool ? new { number = tool.Active, length_offset = tool.Offset, waiting_for = tool.Target } : null,
            feed_override_percent = status?.FeedOverridePercent,
            playing = status?.IsPlaying,
            job = status?.Job is { } job ? new { line = job.Line, percent = job.Percent, elapsed_seconds = job.ElapsedSeconds } : null,
            follows_height_map = status?.FollowsHeightMap,
            travel = travel is null ? null : new
            {
                x = new { min = travel.X.Min, max = travel.X.Max },
                y = new { min = travel.Y.Min, max = travel.Y.Max },
                z = new { min = travel.Z.Min, max = travel.Z.Max },
            },
            status_age_seconds = session.StatusUtc is { } at ? Math.Round((DateTime.UtcNow - at).TotalSeconds, 1) : (double?)null,
            open_notifications = notifications.Get(session).OpenCount,
        };
    }

    /// <summary>What a machine reported and nobody answered yet.</summary>
    public static object Notification(IMachineNotification notification) => new
    {
        id = notification.Id.ToString("N"),
        kind = notification.Kind,
        title = notification.Title.ToString(),
        message = notification.Message.ToString(),
        raised = notification.RaisedUtc,
        open = notification.IsOpen,
        resolution = notification.Resolution?.ToString(),
        actions = notification.IsOpen ? notification.Actions.Select(a => a.Label.ToString()).ToList() : null,
    };

    private static object? Axes(double[]? position) => position is { Length: >= 3 }
        ? new { x = position[0], y = position[1], z = position[2], a = position.Length > 3 ? position[3] : (double?)null }
        : null;

    private static string JsonNamingPolicyName(string name) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
}
