namespace TinkerCNC.Host.Together;

/// <summary>What somebody is doing right now, for the others to see.</summary>
/// <param name="Text">In a few words: "Starting a job". A text of the app, or the words an AI said itself.</param>
/// <param name="Machine">The address of the machine they look at or work on.</param>
/// <param name="Setup">The id of the setup they look at or change.</param>
public sealed record Activity(Text Text, string? Machine = null, long? Setup = null);

/// <summary>Somebody who is here: the user's dashboard, or an AI.</summary>
public sealed record Participant(string Id, string Name, bool Ai, string Color, DateTime Since, DateTime Seen, Activity? Doing);

/// <summary>
/// Who is here. The user works with one AI at a time: the first AI that comes takes the seat and keeps it
/// until it leaves, has been quiet for <see cref="SeatHeld"/>, or the user sends it away. An AI whose tool is still
/// running (it waits for a click) is not quiet.
/// </summary>
public sealed class Presence(TimeProvider? clock = null)
{
    /// <summary>How long a quiet AI keeps its seat.</summary>
    public static readonly TimeSpan SeatHeld = TimeSpan.FromMinutes(3);

    /// <summary>How long what somebody said about themselves (<see cref="Say"/>) stands against what their tools say.</summary>
    public static readonly TimeSpan SaidHeld = TimeSpan.FromMinutes(1);

    /// <summary>The dashboards hear about people this often at most; what happens in between is told together.</summary>
    public static readonly TimeSpan AnnounceEvery = TimeSpan.FromMilliseconds(300);

    private static readonly string[] Colors = ["#3D8BFD", "#D6336C", "#12B886", "#F08C00", "#7950F2"];
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, Person> _all = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _colors = new(StringComparer.Ordinal); // somebody who comes back looks the same
    private readonly HashSet<string> _sentAway = new(StringComparer.Ordinal);
    private int _windows;
    private long? _announced;   // when the dashboards were told last (Environment.TickCount64)
    private bool _announcing;   // telling them is already on its way
    private bool _sweeping;     // looking for a quiet AI is already on its way

    /// <summary>How long the user stays after the last dashboard closed: one that reloads is back by then.</summary>
    public TimeSpan WindowGrace { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Somebody came, left, or does something else. Raised from any thread, a few times a second at most.</summary>
    public event Action? Changed;

    /// <summary>Somebody is no longer here (their id): they left, went quiet, or were sent away.</summary>
    public event Action<string>? Left;

    public IReadOnlyList<Participant> Participants
    {
        get { lock (_gate) return _all.Values.Select(p => p.Now).OrderBy(p => p.Since).ToList(); }
    }

    /// <summary>How many dashboards are open right now: the user can be asked while at least one is.</summary>
    public int Windows
    {
        get { lock (_gate) return _windows; }
    }

    /// <summary>The AI that has the seat, or null.</summary>
    public Participant? Seat
    {
        get
        {
            List<string> gone;
            Participant? seat;
            lock (_gate)
            {
                gone = Expire();
                seat = _all.Values.FirstOrDefault(p => p.Now.Ai)?.Now;
            }
            Tell(gone);
            return seat;
        }
    }

    /// <summary>
    /// Notes that an actor is here and what it is doing; without <paramref name="doing"/> what was known stays. An AI
    /// is refused (a <see cref="NotAllowedException"/>) while another AI has the seat, and after the user sent it away.
    /// </summary>
    public Participant Touch(Actor actor, Activity? doing = null) =>
        Enter(actor, (known, _) => (doing ?? known, doing is null ? null : DateTime.MinValue));

    /// <summary>
    /// What somebody says they are doing. It stands for <see cref="SaidHeld"/>, or until their next change, so the
    /// tools an AI calls meanwhile do not write over it.
    /// </summary>
    public Participant Say(Actor actor, Activity doing) =>
        Enter(actor, (_, now) => (doing, now + SaidHeld));

    /// <summary>
    /// What a tool that only looks at something says about its caller: the text gives way to one that was said, and
    /// the machine and the setup stay as they are where <paramref name="doing"/> names none.
    /// </summary>
    public Participant Note(Actor actor, Activity doing) =>
        Enter(actor, (known, now) => (Merge(known, doing, keepText: Held(actor.Id, now)), null));

    /// <summary>What somebody just did: replaces the text; the machine and the setup stay where <paramref name="doing"/> names none.</summary>
    public Participant Did(Actor actor, Activity doing) =>
        Enter(actor, (known, _) => (Merge(known, doing, keepText: false), DateTime.MinValue));

    /// <summary>
    /// Marks an actor as busy until the result is disposed: an AI that waits for the user's click or for long work
    /// makes no calls, and keeps its seat all the same.
    /// </summary>
    public IDisposable Working(Actor actor)
    {
        Person? person;
        lock (_gate)
        {
            if (_all.TryGetValue(actor.Id, out person)) person.Working++;
        }
        return new Ending(() =>
        {
            lock (_gate)
            {
                if (person is null) return;
                person.Working--;
                person.Now = person.Now with { Seen = Now };
            }
        });
    }

    /// <summary>
    /// A dashboard is open until the result is disposed. The user is here while at least one is, and a moment
    /// longer (<see cref="WindowGrace"/>), so a reload does not look like leaving.
    /// </summary>
    public IDisposable Window()
    {
        lock (_gate) _windows++;
        Touch(Actor.User);
        return new Ending(() =>
        {
            lock (_gate) _windows--;
            Later(WindowGrace, () => Remove(Actor.User.Id, onlyWithoutWindow: true));
        });
    }

    public void Leave(string actorId) => Remove(actorId, onlyWithoutWindow: false);

    /// <summary>
    /// The user sends an AI away: its seat is free at once, and its calls are refused until it comes back on purpose
    /// (<see cref="Return"/>). False when no AI with this id is here.
    /// </summary>
    public bool SendAway(string actorId)
    {
        lock (_gate)
        {
            if (!_all.TryGetValue(actorId, out var person) || !person.Now.Ai) return false;
            _sentAway.Add(actorId);
            _all.Remove(actorId);
        }
        Tell([actorId]);
        return true;
    }

    /// <summary>An AI that was sent away comes back, because the user asked it to. Refused while another AI has the seat.</summary>
    public Participant Return(Actor actor)
    {
        bool away;
        lock (_gate) away = _sentAway.Remove(actor.Id);
        try
        {
            return Touch(actor);
        }
        catch (NotAllowedException) when (away)
        {
            lock (_gate) _sentAway.Add(actor.Id);
            throw;
        }
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    // The one way in. "next" answers what the actor is doing from now on, and until when that stands as something
    // they said themselves (null leaves that as it was).
    private Participant Enter(Actor actor, Func<Activity?, DateTime, (Activity? Doing, DateTime? Held)> next)
    {
        Participant entered;
        List<string> gone;
        NotAllowedException? refused = null;
        lock (_gate)
        {
            gone = Expire();
            var now = Now;
            entered = null!;
            if (actor.Ai && _all.Values.FirstOrDefault(p => p.Now.Ai && p.Now.Id != actor.Id) is { } other)
            {
                refused = new NotAllowedException(
                    $"{other.Now.Name} is working in TinkerCNC (last active {Math.Max(0, Math.Round((now - other.Now.Seen).TotalSeconds))} s ago). " +
                    "TinkerCNC takes one AI at a time. Tell the user: they can send it away in the dashboard, or wait; " +
                    $"its place is free once it has been quiet for {SeatHeld.TotalMinutes:0} minutes.");
            }
            else if (actor.Ai && _sentAway.Contains(actor.Id))
            {
                refused = new NotAllowedException(
                    "The user sent you away in the TinkerCNC dashboard. Stop working in it and tell them what is unfinished. " +
                    "Only when they ask you to go on, call join_dashboard.");
            }
            else
            {
                if (!_all.TryGetValue(actor.Id, out var person))
                {
                    if (!_colors.TryGetValue(actor.Id, out var color)) _colors[actor.Id] = color = Colors[_colors.Count % Colors.Length];
                    _all[actor.Id] = person = new Person { Now = new Participant(actor.Id, actor.Name, actor.Ai, color, now, now, null) };
                }
                var (doing, held) = next(person.Now.Doing, now);
                person.Now = person.Now with { Name = actor.Name, Seen = now, Doing = doing };
                if (held is { } until) person.SaidUntil = until;
                entered = person.Now;
                if (actor.Ai) Sweep(SeatHeld);
            }
        }
        Tell(gone);
        if (refused is not null) throw refused;
        Announce();
        return entered;
    }

    private void Remove(string actorId, bool onlyWithoutWindow)
    {
        lock (_gate)
        {
            if ((onlyWithoutWindow && _windows > 0) || !_all.Remove(actorId)) return;
        }
        Tell([actorId]);
    }

    private void Tell(List<string> gone)
    {
        if (gone.Count == 0) return;
        foreach (var id in gone) Left?.Invoke(id);
        Announce();
    }

    // Inside the lock.
    private bool Held(string actorId, DateTime now) => _all.TryGetValue(actorId, out var person) && person.SaidUntil > now;

    private static Activity Merge(Activity? known, Activity doing, bool keepText) => known is null ? doing : new Activity(
        keepText ? known.Text : doing.Text, doing.Machine ?? known.Machine, doing.Setup ?? known.Setup);

    // Inside the lock: an AI that went quiet gives up its seat; so does a user who has no dashboard open.
    private List<string> Expire()
    {
        var limit = Now - SeatHeld;
        var quiet = _all.Values.Where(p => p.Working == 0 && p.Now.Seen < limit && (p.Now.Ai || _windows == 0)).Select(p => p.Now.Id).ToList();
        foreach (var id in quiet) _all.Remove(id);
        return quiet;
    }

    // Inside the lock: looks again when the seat may be free, so the dashboards see a quiet AI go without anybody asking.
    private void Sweep(TimeSpan wait)
    {
        if (_sweeping) return;
        _sweeping = true;
        Later(wait + TimeSpan.FromSeconds(1), () =>
        {
            List<string> gone;
            lock (_gate)
            {
                _sweeping = false;
                gone = Expire();
                if (_all.Values.FirstOrDefault(p => p.Now.Ai) is { } still)
                {
                    var left = still.Now.Seen + SeatHeld - Now;
                    Sweep(left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(10)); // past its time but busy: look again soon
                }
            }
            Tell(gone);
        });
    }

    private void Announce()
    {
        bool now;
        lock (_gate)
        {
            if (_announcing) return;
            var since = _announced is { } last ? TimeSpan.FromMilliseconds(Environment.TickCount64 - last) : AnnounceEvery;
            now = since >= AnnounceEvery;
            if (now)
            {
                _announced = Environment.TickCount64;
            }
            else
            {
                _announcing = true;
                Later(AnnounceEvery - since, () =>
                {
                    lock (_gate)
                    {
                        _announcing = false;
                        _announced = Environment.TickCount64;
                    }
                    Changed?.Invoke();
                });
            }
        }
        // Outside the lock: who listens reads the list anew, so a later one never shows an older state.
        if (now) Changed?.Invoke();
    }

    private static void Later(TimeSpan wait, Action work) => _ = Task.Run(async () =>
    {
        await Task.Delay(wait);
        work();
    });

    private sealed class Person
    {
        public required Participant Now { get; set; }
        public DateTime SaidUntil { get; set; }
        public int Working { get; set; }
    }

    private sealed class Ending(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
