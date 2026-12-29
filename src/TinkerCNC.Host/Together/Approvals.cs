using System.Collections.Concurrent;

namespace TinkerCNC.Host.Together;

/// <summary>A step that is the user's to allow and waits for their click.</summary>
/// <param name="Actor">The name of the AI that asks.</param>
/// <param name="What">The step, in a few words: "Start pocket.nc on Z1".</param>
public sealed record Approval(string Id, string Actor, Text What, DateTime At)
{
    /// <summary>The id of the AI that asks, as in the list of participants.</summary>
    public string? ActorId { get; init; }

    /// <summary>The address of the machine the step is for; null when it is for none.</summary>
    public string? Machine { get; init; }

    /// <summary>Nothing brings back what the step takes away.</summary>
    public bool ForGood { get; init; }

    /// <summary>What the user says yes to, line by line: what would run, or what would be lost.</summary>
    public IReadOnlyList<Text>? Wording { get; init; }
}

/// <summary>
/// Some steps are the user's to allow: everything that makes a machine move, cut, or forget an alarm, and what
/// cannot be taken back. An AI's tool asks here and waits; the dashboard shows the question, with what it is about,
/// and the user allows or declines it. What the user does at the dashboard passes at once.
/// </summary>
public sealed class Approvals(Presence presence)
{
    /// <summary>How long a question waits before it counts as declined.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    private enum Verdict
    {
        Allowed,
        Declined,
        Withdrawn,
        GivenUp,
    }

    // What an AI is told when the answer was not a yes.
    private static readonly IReadOnlyDictionary<Verdict, Func<Approvals, string, string>> Refusals = new Dictionary<Verdict, Func<Approvals, string, string>>
    {
        [Verdict.Declined] = (_, what) => $"The user declined: {what}.",
        [Verdict.Withdrawn] = (_, what) => $"\"{what}\" was not done: you are no longer here.",
        [Verdict.GivenUp] = (all, what) => all.NoDashboard
            ? $"\"{what}\" was not done: the TinkerCNC dashboard was closed before the user answered. Ask them to open it, then try again."
            : $"\"{what}\" waited {Patience.TotalMinutes:0} minutes for the user's click and was not allowed. Ask them, then try again.",
    };

    private readonly ConcurrentDictionary<string, (Approval Asked, TaskCompletionSource<Verdict> Answer)> _open = new();

    private bool NoDashboard => presence.Windows == 0;

    /// <summary>How long a question outlives the last dashboard: one that reloads shows it again.</summary>
    public TimeSpan WindowGrace { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A question was asked, answered or taken back. Raised from any thread.</summary>
    public event Action? Changed;

    public IReadOnlyList<Approval> Open => _open.Values.Select(o => o.Asked).OrderBy(a => a.At).ToList();

    /// <summary>
    /// Makes sure the user allows <paramref name="what"/>. The user's own steps pass at once. For an AI it waits for
    /// the click; it throws a <see cref="NotAllowedException"/> when the user declines, does not answer in time,
    /// closes the dashboard, sends the AI away, or no dashboard is open to ask in.
    /// </summary>
    public async Task RequireAsync(
        Actor actor, Text what, CancellationToken stop = default, bool forGood = false, IReadOnlyList<Text>? wording = null, string? machine = null)
    {
        if (!actor.Ai) return;
        stop.ThrowIfCancellationRequested();
        if (presence.Windows == 0)
            throw new NotAllowedException($"\"{what}\" needs the user's click, but no TinkerCNC dashboard is open to ask in. Ask them to open TinkerCNC, then try again.");
        var asked = new Approval(NewId(), actor.Name, what, DateTime.UtcNow) { ActorId = actor.Id, Machine = machine, ForGood = forGood, Wording = wording };
        var answer = new TaskCompletionSource<Verdict>(TaskCreationOptions.RunContinuationsAsynchronously);
        _open[asked.Id] = (asked, answer);
        Changed?.Invoke();
        try
        {
            var verdict = await AnswerAsync();
            if (Refusals.TryGetValue(verdict, out var refusal)) throw new NotAllowedException(refusal(this, what.ToString()));
        }
        finally
        {
            _open.TryRemove(asked.Id, out _);
            Changed?.Invoke();
        }

        async Task<Verdict> AnswerAsync()
        {
            var started = Environment.TickCount64;
            long? closed = null; // since when no dashboard is open
            var look = TimeSpan.FromMilliseconds(Math.Clamp(WindowGrace.TotalMilliseconds / 4, 10, 1000));
            while (true)
            {
                try
                {
                    return await answer.Task.WaitAsync(look, stop);
                }
                catch (TimeoutException)
                {
                    var now = Environment.TickCount64;
                    closed = presence.Windows > 0 ? null : closed ?? now;
                    // TrySetResult fails when the user's click came at this very moment: then the click counts.
                    if (now - started >= Patience.TotalMilliseconds || now - closed >= WindowGrace.TotalMilliseconds) answer.TrySetResult(Verdict.GivenUp);
                }
            }
        }
    }

    /// <summary>The user's answer from the dashboard. False when the question is no longer open.</summary>
    public bool Answer(string id, bool allow) =>
        _open.TryGetValue(id, out var open) && open.Answer.TrySetResult(allow ? Verdict.Allowed : Verdict.Declined);

    /// <summary>Takes back everything an AI asks: it left, so nobody waits for the answer.</summary>
    public void Withdraw(string actorId)
    {
        foreach (var (asked, answer) in _open.Values.Where(o => o.Asked.ActorId == actorId)) answer.TrySetResult(Verdict.Withdrawn);
    }

    private string NewId()
    {
        while (true)
        {
            var id = "q" + Guid.NewGuid().ToString("N")[..8];
            if (!_open.ContainsKey(id)) return id;
        }
    }
}
