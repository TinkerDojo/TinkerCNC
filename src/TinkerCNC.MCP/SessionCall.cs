namespace TinkerCNC.MCP;

/// <summary>
/// The tool call that is being handled: which tool, who called it, and when the caller no longer waits. It is set
/// around every call, whichever door it came through, and flows with the work, so a tool needs no extra parameters
/// for it.
/// </summary>
/// <param name="Actor">Who called; null when the door does not know (then the request says it).</param>
/// <param name="Stop">Ends when the caller cancelled the call.</param>
public sealed class SessionCall(string tool, string title, bool readOnly, bool userStep, Actor? actor, CancellationToken stop)
{
    private static readonly AsyncLocal<SessionCall?> Here = new();

    public string Tool => tool;

    public string Title => title;

    public bool ReadOnly => readOnly;

    /// <summary>The tool's step is the user's (<see cref="UserStepAttribute"/>).</summary>
    public bool UserStep => userStep;

    public Actor? Actor => actor;

    public CancellationToken Stop => stop;

    /// <summary>The user was asked, or the call was the user's own (<see cref="Workspace.ConfirmAsync"/>).</summary>
    public bool Confirmed { get; set; }

    /// <summary>
    /// Why the tool could not do it, as the services said it. The dashboard shows it in its own language, and a part
    /// of it that knows the kind of error can still tell (a name that is taken); an AI gets the words in English.
    /// </summary>
    public Exception? Error { get; set; }

    /// <summary>The call this code runs for, or null.</summary>
    public static SessionCall? Current => Here.Value;

    /// <summary>Makes a call the current one until the result is disposed.</summary>
    public static IDisposable Begin(SessionCall call)
    {
        var before = Here.Value;
        Here.Value = call;
        return new Ending(before);
    }

    private sealed class Ending(SessionCall? before) : IDisposable
    {
        public void Dispose() => Here.Value = before;
    }
}
