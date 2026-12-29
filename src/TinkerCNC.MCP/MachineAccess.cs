namespace TinkerCNC.MCP;

/// <summary>The machine a user's step is for.</summary>
internal static class MachineAccess
{
    /// <summary>
    /// The machine, connected and able to take a command now: the user is not asked for what the machine would drop
    /// (it reads nothing else while a file is transferred).
    /// </summary>
    public static MachineSession Ready(this Workspace workspace, string machine)
    {
        var session = workspace.Connected(machine);
        session.EnsureTakesCommands();
        return session;
    }
}
