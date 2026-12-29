namespace TinkerCNC.Host.Together;

// Who is acting. The dashboard is the user's; an AI works through the tools of the MCP server (TinkerCNC.MCP).

/// <summary>Who does something: the user at the dashboard, or an AI that works through the tools.</summary>
/// <param name="Name">For an AI, as its client names itself ("Claude Code"). The dashboard shows the user in its own language.</param>
public sealed record Actor(string Id, string Name, bool Ai)
{
    /// <summary>The person at the dashboard.</summary>
    public static readonly Actor User = new("user", "The user", false);

    /// <summary>An AI whose name is not known.</summary>
    public static readonly Actor Assistant = new("ai", "AI", true);
}

/// <summary>Says who is acting right now. The app answers it from the call that is being handled.</summary>
public interface IActorSource
{
    Actor Current { get; }
}

/// <summary>
/// An AI may not do this now: another AI has the seat, the user sent it away, or the user did not allow the step.
/// The message is for the AI, in English: it says what is wrong and what would work. The user never reads it.
/// </summary>
public sealed class NotAllowedException(string message) : InvalidOperationException(message);
