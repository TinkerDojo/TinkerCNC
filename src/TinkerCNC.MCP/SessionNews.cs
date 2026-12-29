using System.Text;

namespace TinkerCNC.MCP;

/// <summary>
/// Tells an AI what happened since it last called a tool: the user goes on working at the dashboard while the AI
/// works, a machine reports an alarm or ends its job, and an AI only learns of it when somebody says so. The text
/// goes to the AI behind the tool's own answer.
/// </summary>
public sealed class SessionNews(WorkLog log, Presence presence, SessionClients clients)
{
    private const int Lines = 6;
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _seen = new(StringComparer.Ordinal); // actor id: the entry of the log it knows of

    /// <summary>What <paramref name="actor"/> does not know yet, in a few lines; null when there is nothing. Said once.</summary>
    public string? For(Actor actor)
    {
        if (!actor.Ai || presence.Seat?.Id != actor.Id) return null; // one that was refused is told nothing about the machines
        IReadOnlyList<Happening> missed;
        lock (_gate)
        {
            var known = _seen.TryGetValue(actor.Id, out var since);
            var now = log.Latest;
            _seen[actor.Id] = now;
            if (!known)
            {
                return clients.WasRestored(actor.Id)
                    ? "TinkerCNC was started again since your last call. Setups and queues are kept; the connections to the machines ended with it, and a program that was loaded is gone. Call get_briefing before you go on."
                    : null;
            }
            missed = log.Since(since);
        }
        return Tell(missed.Where(h => h.ActorId != actor.Id).ToList());
    }

    private static string? Tell(List<Happening> missed)
    {
        if (missed.Count == 0) return null;
        // The same thing done several times in a row is one line.
        var lines = new List<(string Line, int Times)>();
        foreach (var happened in missed)
        {
            var line = $"{Who(happened)}: {happened.What}";
            if (lines.Count > 0 && lines[^1].Line == line) lines[^1] = (line, lines[^1].Times + 1);
            else lines.Add((line, 1));
        }
        var text = new StringBuilder("Since your last call:");
        if (lines.Count > Lines) text.Append($"\n- {lines.Count - Lines} earlier things, then:");
        foreach (var (line, times) in lines.TakeLast(Lines))
        {
            text.Append($"\n- {line}");
            if (times > 1) text.Append($", {times} times");
        }
        return text.Append("\nRead again what you need of it before you go on (get_machine, get_job, list_queue).").ToString();
    }

    // The user is "the user" to an AI; a machine that reported something is named, and so is another AI.
    private static string Who(Happening happened) => happened.ActorId == Actor.User.Id ? "the user" : happened.By;
}
