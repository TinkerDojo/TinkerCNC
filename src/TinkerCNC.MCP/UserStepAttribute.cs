namespace TinkerCNC.MCP;

/// <summary>
/// Marks a tool whose step is the user's: it makes a machine move, cut or forget an alarm, or takes something away
/// for good. Such a tool calls <see cref="Workspace.ConfirmAsync"/> before it acts: the user's own call passes at
/// once, an AI's call waits for the user's click in the dashboard. A client is told so with the tool's description.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UserStepAttribute : Attribute
{
    /// <summary>What every such tool's description ends with.</summary>
    public const string Note = " When an AI calls it, it waits for the user's click in the TinkerCNC dashboard (up to two minutes) and is refused when no dashboard is open.";
}

/// <summary>
/// Marks a tool that changes something and is still an AI's to use without asking. It says why: the step can neither
/// make a machine move, cut or forget an alarm, nor switch something on, nor take something away for good. Every tool
/// that changes something carries this or <see cref="UserStepAttribute"/>, so nobody adds one without deciding (the
/// tests hold them to it). When in doubt, the step is the user's.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OwnStepAttribute(string why) : Attribute
{
    public string Why => why;
}
