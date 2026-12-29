namespace TinkerCNC.MCP;

/// <summary>A machine's console: what was sent to it, what it said, and a command for it.</summary>
[McpServerToolType]
public sealed class ConsoleTools(Workspace workspace)
{
    private const int MostLines = 1000;

    [McpServerTool(Name = "get_console", Title = "Read a machine's console", ReadOnly = true, OpenWorld = false)]
    [Description("Reads the last lines of a machine's console, the oldest of them first: what the app sent to the machine, what it answered, its alarms, and the app's own notes. The app keeps the last 1000 lines since it started. Sends nothing to the machine.")]
    public Task<CallToolResult> GetConsole(
        [Description("The machine, by address or name.")] string machine,
        [Description("How many lines to read, 1 to 1000, counted from the newest.")] int last = 30,
        [Description("How many of the newest lines to leave out, to read further back.")] int skip = 0,
        [Description("Only lines of these kinds: sent (to the machine), received (from it), alarm, error, system (the app's own notes). Leave out for all.")] LogKind[]? kinds = null,
        [Description("Only lines from this time on (UTC, as in 2026-01-31T14:05:00Z), for example the sent_at of send_command.")] DateTime? since = null) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Console"), session.Address);
        var from = since is { } time ? Utc(time) : DateTime.MinValue;
        var matching = session.Log.Where(line => (kinds is not { Length: > 0 } || kinds.Contains(line.Kind)) && Utc(line.Time) >= from).ToList();
        return new
        {
            machine = session.Address,
            matching = matching.Count,
            status_reports_logged = session.LogStatusReports,
            lines = matching.SkipLast(Math.Max(0, skip)).TakeLast(Math.Clamp(last, 1, MostLines))
                .Select(line => new { at = Utc(line.Time), kind = line.Kind, text = line.Text }).ToList(),
        };
    });

    [UserStep]
    [McpServerTool(Name = "send_command", Title = "Send a command to a machine", Destructive = false, OpenWorld = false)]
    [Description("Sends one line of text to the machine exactly as it is written: G-code or a command of its firmware. Nothing checks what it does. Use it only for what no other tool does, and never to get around a refusal. The machine's answer comes a moment later: read it with get_console and the sent_at of this answer." + UserStepAttribute.Note)]
    public Task<CallToolResult> SendCommand(
        [Description("The machine, by address or name.")] string machine,
        [Description("The command, one line (\"G0 X10 Y10\", \"diagnose\").")] string command,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        var line = MachineSession.TypedCommand(command);
        var step = McpTexts.Of("Did.SendCommand", Workspace.Short(line));
        await workspace.ConfirmAsync(step, stop, session.Address,
            wording: [McpTexts.Of("Ask.SendCommand"), Text.Plain(line), ControlWording.StateNow(session)]);
        var sentAt = workspace.Now;
        await session.SendAsync(line);
        workspace.Did(step, session.Address);
        return new { machine = session.Address, sent = line, sent_at = sentAt };
    });

    [OwnStep("Empties the app's own view of the lines; nothing is sent, and the machine keeps nothing of them.")]
    [McpServerTool(Name = "clear_console", Title = "Clear a machine's console", Destructive = true, OpenWorld = false)]
    [Description("Empties the lines the app shows in a machine's console, in every open dashboard. They cannot be read again. Sends nothing to the machine and changes nothing on it.")]
    public Task<CallToolResult> ClearConsole(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var lines = session.Log.Count;
        session.ClearLog();
        workspace.Did(McpTexts.Of("Did.ClearConsole"), session.Address);
        return new { machine = session.Address, cleared = lines };
    });

    [OwnStep("Changes only what the app writes down of the reports the machine sends anyway.")]
    [McpServerTool(Name = "set_console_status_reports", Title = "Log the status reports", Destructive = false, OpenWorld = false)]
    [Description("Says whether the console also logs every status report of the machine (about two a second, so they push the other lines out soon). Off unless somebody switched it on; it applies to every open dashboard. Sends nothing to the machine.")]
    public Task<CallToolResult> SetConsoleStatusReports(
        [Description("The machine, by address or name.")] string machine,
        [Description("True to log them, false to leave them out.")] bool on) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        session.LogStatusReports = on;
        workspace.Did(on ? McpTexts.Of("Did.LogStatusOn") : McpTexts.Of("Did.LogStatusOff"), session.Address);
        return new { machine = session.Address, status_reports_logged = session.LogStatusReports };
    });

    // The console keeps local times. A time without a zone is taken for UTC, as the answers write it.
    private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
}
