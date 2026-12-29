using TinkerCNC.Motion;

namespace TinkerCNC.MCP;

/// <summary>The controls of a machine: what its buttons in the dashboard do.</summary>
[McpServerToolType]
public sealed class ControlTools(Workspace workspace)
{
    [OwnStep("Stops the motion where it is; nothing moves, and the program can go on.")]
    [McpServerTool(Name = "hold_machine", Title = "Hold a machine", Destructive = false, OpenWorld = false)]
    [Description("Holds the machine at once (feed hold): it stops moving where it is and keeps its position and the running program; the spindle keeps turning. resume_machine lets it go on. Use it when something looks wrong. Moves nothing.")]
    public Task<CallToolResult> HoldMachine(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        await session.FeedHoldAsync();
        workspace.Did(McpTexts.Of("Did.Hold"), session.Address);
        return new { machine = session.Address, sent = "feed hold" };
    });

    [UserStep]
    [McpServerTool(Name = "resume_machine", Title = "Let a held machine go on", Destructive = false, OpenWorld = false)]
    [Description("Lets a machine go on after a hold (cycle start): the head moves again and a held program cuts on from where it stopped. A job that waits for the go at the start of its queue entry starts with it. A job that was paused with pause_job goes on with resume_job instead, and an alarm is cleared with unlock_machine." + UserStepAttribute.Note)]
    public Task<CallToolResult> ResumeMachine(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        var step = McpTexts.Of("Did.Resume");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.Resume"), ControlWording.StateNow(session)]);
        await session.CycleStartAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, sent = "cycle start" };
    });

    [UserStep]
    [McpServerTool(Name = "home_machine", Title = "Home a machine", Destructive = false, OpenWorld = false)]
    [Description("Sends all axes of the machine to their switches ($H), so its positions are its own again. The head moves across the whole machine: nothing may stand in its way." + UserStepAttribute.Note)]
    public Task<CallToolResult> HomeMachine(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        session.EnsureHeadIsFree();
        var step = McpTexts.Of("Did.Home");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.Home")]);
        await session.HomeAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, sent = "$H" };
    });

    [UserStep]
    [McpServerTool(Name = "unlock_machine", Title = "Clear a machine's alarm", Destructive = false, OpenWorld = false)]
    [Description("Clears the alarm a machine locked itself with ($X), so it takes commands again. Moves nothing itself, and does not remove the cause: read what the machine said first (get_machine, get_console). The positions may be wrong until the machine is homed." + UserStepAttribute.Note)]
    public Task<CallToolResult> UnlockMachine(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        var step = McpTexts.Of("Did.Unlock");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: ControlWording.Unlock(session));
        await session.UnlockAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, sent = "$X" };
    });

    [OwnStep("Halts the machine and drops what it still held; it moves nothing and leaves the machine locked in an alarm.")]
    [McpServerTool(Name = "reset_machine", Title = "Reset a machine", Destructive = false, OpenWorld = false)]
    [Description("Halts the machine at once (soft reset, Ctrl-X): it stops, drops the moves and commands it still held and locks itself in an alarm. A running program ends and cannot be resumed with resume_machine. For an emergency, or to clear a machine that is stuck; hold_machine stops it without ending the program. Moves nothing. Afterwards the machine has to be unlocked and homed.")]
    public Task<CallToolResult> ResetMachine(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        await session.ResetAsync();
        workspace.Did(McpTexts.Of("Did.Reset"), session.Address);
        return new { machine = session.Address, sent = "reset" };
    });

    [UserStep]
    [McpServerTool(Name = "jog_machine", Title = "Jog the head", Destructive = false, OpenWorld = false)]
    [Description("Moves the head by a distance from where it is, as a rapid move in a straight line, on one axis or several at once. It does not lift first and is not checked against the machine's travel: look at where the head is (get_machine) before you ask for it. Refused while the machine is not idle or runs a program. move_machine goes to a position instead." + UserStepAttribute.Note)]
    public Task<CallToolResult> JogMachine(
        [Description("The machine, by address or name.")] string machine,
        [Description("Millimetres along X: positive to the right, negative to the left.")] double? x = null,
        [Description("Millimetres along Y: positive to the back, negative to the front.")] double? y = null,
        [Description("Millimetres along Z: positive up, negative down.")] double? z = null,
        [Description("Degrees the rotary axis turns: positive one way, negative back.")] double? a = null,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        double[] by = [x ?? 0, y ?? 0, z ?? 0, a ?? 0];
        session.EnsureCanJog(by[0], by[1], by[2], by[3]);
        var step = McpTexts.Of("Did.Jog", ControlWording.Distances(by));
        await workspace.ConfirmAsync(step, stop, session.Address, wording: ControlWording.Jog(session, by));
        await session.JogAsync(by[0], by[1], by[2], by[3]);
        workspace.Did(step, session.Address);
        return new { machine = session.Address, jogged = new { x, y, z, a } };
    });

    [UserStep]
    [McpServerTool(Name = "move_machine", Title = "Move the head to a position", Destructive = false, OpenWorld = false)]
    [Description("Moves the head to a position, as rapid moves. Axes that are left out stay where they are, except that the head stays up at the clearance height after it was lifted and no z is given. Refused outside the machine's travel, while the travel is not known, and while the machine is not idle. jog_machine moves by a distance instead." + UserStepAttribute.Note)]
    public Task<CallToolResult> MoveMachine(
        [Description("The machine, by address or name.")] string machine,
        [Description("What the position is measured from: work (the work origin, like the program) or machine (the machine's own coordinates, usually negative numbers). Mixing them up sends the head to another place.")] CoordinateFrame coordinates,
        [Description("The X to go to, in millimetres. Leave out to keep it.")] double? x = null,
        [Description("The Y to go to, in millimetres. Leave out to keep it.")] double? y = null,
        [Description("The Z to go to, in millimetres. Leave out to keep it (or to stay at the clearance height after a lift).")] double? z = null,
        [Description("Rise to the clearance height first, move across, then go down to z. False moves in one straight line, through whatever stands in between.")] bool lift_first = true,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        var request = new GoToRequest(x, y, z, coordinates, lift_first);
        session.PlanGoTo(request);
        var step = McpTexts.Of("Did.Move", ControlWording.Position(request));
        await workspace.ConfirmAsync(step, stop, session.Address, wording: ControlWording.Move(session, request));
        var plan = await session.GoToAsync(request); // planned anew: the head may have moved while the question stood
        workspace.Did(step, session.Address);
        return new
        {
            machine = session.Address,
            sent = plan.Commands,
            machine_target = new { x = Math.Round(plan.Target[0], 3), y = Math.Round(plan.Target[1], 3), z = Math.Round(plan.Target[2], 3) },
        };
    });
}
