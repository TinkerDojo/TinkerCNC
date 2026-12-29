using TinkerCNC.Host.Notifications;

namespace TinkerCNC.MCP;

/// <summary>Something that was done or that a machine reported, for the one who was not looking.</summary>
/// <param name="Number">Counts up with every entry.</param>
/// <param name="By">Who did it: "The user", the name of an AI, or the name of the machine that reported it.</param>
/// <param name="ActorId">The id of the actor; null for what a machine reported.</param>
/// <param name="Machine">The address of the machine it was about; null when it was about none.</param>
public sealed record Happening(long Number, DateTime At, string By, string? ActorId, Text What, string? Machine);

/// <summary>
/// What happened lately, in the order it happened: what the user and an AI did through the tools, and what the
/// machines reported (an alarm, a tool to change, a job that ended). It is how an AI hears with its next answer what
/// it missed (<see cref="SessionNews"/>); nothing of it is stored, and only the last few hundred are kept.
/// </summary>
public sealed class WorkLog : IDisposable
{
    private const int Kept = 300;
    private readonly object _gate = new();
    private readonly Queue<Happening> _all = new();
    private readonly NotificationCenter? _notifications;
    private readonly TimeProvider _clock;
    private long _number;

    public WorkLog(TimeProvider clock, NotificationCenter? notifications = null)
    {
        _clock = clock;
        _notifications = notifications;
        if (_notifications is not null) _notifications.Raised += Reported;
    }

    /// <summary>The number of the newest entry; 0 when nothing happened yet.</summary>
    public long Latest
    {
        get { lock (_gate) return _number; }
    }

    public Happening Add(Actor actor, Text what, string? machine = null) => Add(actor.Name, actor.Id, what, machine);

    /// <summary>Everything after the entry with this number, the oldest first.</summary>
    public IReadOnlyList<Happening> Since(long number)
    {
        lock (_gate) return _all.Where(h => h.Number > number).ToList();
    }

    /// <summary>The newest entries, the oldest of them first.</summary>
    public IReadOnlyList<Happening> Last(int count)
    {
        lock (_gate) return _all.TakeLast(count).ToList();
    }

    private void Reported(MachineSession session, IMachineNotification notification) =>
        Add(session.Name, null, McpTexts.Of("Log.Reported", notification.Title, notification.Message), session.Address);

    private Happening Add(string by, string? actorId, Text what, string? machine)
    {
        lock (_gate)
        {
            var added = new Happening(++_number, _clock.GetUtcNow().UtcDateTime, by, actorId, what, machine);
            _all.Enqueue(added);
            while (_all.Count > Kept) _all.Dequeue();
            return added;
        }
    }

    public void Dispose()
    {
        if (_notifications is not null) _notifications.Raised -= Reported;
    }
}
