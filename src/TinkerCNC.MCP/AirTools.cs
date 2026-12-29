namespace TinkerCNC.MCP;

/// <summary>A machine's air, and cleaning its bed with it.</summary>
[McpServerToolType]
public sealed class AirTools(Workspace workspace)
{
    [McpServerTool(Name = "get_air", Title = "Read the air and the bed cleaning", ReadOnly = true, OpenWorld = false)]
    [Description("Says whether the app switched a machine's air on (the machine does not report it, so a program's own air does not show here), which output blows, and what a bed cleaning is doing: its phase, the pass it is at, and why the last one did not complete. Sends nothing to the machine.")]
    public Task<CallToolResult> GetAir(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Machine"), session.Address);
        var cleaning = session.BedCleaning;
        return new
        {
            machine = session.Address,
            on = session.Air.IsOn,
            output = session.Air.Output?.Description.ToString(),
            cleaning = Cleaning(cleaning),
            last_problem = cleaning.LastError?.ToString(),
        };
    });

    [UserStep]
    [McpServerTool(Name = "start_air", Title = "Switch the air on", Destructive = false, OpenWorld = false)]
    [Description("Switches a machine's air on; it blows until stop_air. Moves nothing. Refused while a program is moving the head, while the bed is being cleaned, and until the machine's travel is known, which tells which output blows." + UserStepAttribute.Note)]
    public Task<CallToolResult> StartAir(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        session.Air.EnsureCanSwitchOn();
        var step = McpTexts.Of("Did.AirOn");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.AirOn", session.Air.Output?.Description)]);
        await session.Air.SwitchOnAsync();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, on = session.Air.IsOn };
    });

    [OwnStep("Switches off what was switched on here; nothing moves.")]
    [McpServerTool(Name = "stop_air", Title = "Switch the air off", Destructive = false, OpenWorld = false)]
    [Description("Switches off the air that was switched on with start_air or in the dashboard. The air a program switched on itself is left alone, and so is a bed cleaning (stop_bed_cleaning ends that). Moves nothing.")]
    public Task<CallToolResult> StopAir(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        await session.Air.SwitchOffAsync();
        workspace.Did(McpTexts.Of("Did.AirOff"), session.Address);
        return new { machine = session.Address, on = session.Air.IsOn };
    });

    [UserStep]
    [McpServerTool(Name = "start_bed_cleaning", Title = "Clean the bed", Destructive = false, OpenWorld = false)]
    [Description("Cleans the bed with the air: the head rises to the clearance height, sweeps the machine's whole travel with the air on and goes back to where it was. A running program is paused for it and goes on by itself afterwards; one the user paused stays paused. Answers as soon as the cleaning has begun, which then takes minutes: get_air says how far it is." + UserStepAttribute.Note)]
    public Task<CallToolResult> StartBedCleaning(
        [Description("The machine, by address or name.")] string machine,
        [Description("How many times to sweep the bed, 1 to 3.")] int passes = 1,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Ready(machine);
        var cleaning = session.BedCleaning;
        var pauses = BedCleaning.PausesJobIn(cleaning.EnsureCanStart(passes).Status);
        var step = McpTexts.Of("Did.CleanBed", passes);
        await workspace.ConfirmAsync(step, stop, session.Address, wording: pauses
            ? [McpTexts.Of("Ask.CleanBedInJob"), McpTexts.Of("Ask.CleanBed", passes)]
            : [McpTexts.Of("Ask.CleanBed", passes)]);
        // What the user allowed did not touch a program: one that started while the question stood is not paused for it.
        if (!pauses && BedCleaning.PausesJobIn(session.Status)) throw new LocalizedException(McpTexts.Of("Bed.ProgramStarted"));
        cleaning.Start(passes);
        workspace.Did(step, session.Address);
        return new { machine = session.Address, cleaning = Cleaning(cleaning) };
    });

    // The user's: motion follows the call.
    [UserStep]
    [McpServerTool(Name = "stop_bed_cleaning", Title = "End the bed cleaning early", Destructive = false, OpenWorld = false)]
    [Description("Ends a bed cleaning before it is through: the air goes off, the head goes back to where it was, and a program the cleaning paused goes on. To stop the head where it is, use hold_machine or reset_machine." + UserStepAttribute.Note)]
    public Task<CallToolResult> StopBedCleaning(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var cleaning = session.BedCleaning;
        cleaning.EnsureRunning();
        var step = McpTexts.Of("Did.StopCleaning");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: cleaning.PausesJob
            ? [McpTexts.Of("Ask.StopCleaning"), McpTexts.Of("Ask.StopCleaningInJob")]
            : [McpTexts.Of("Ask.StopCleaning")]);
        cleaning.EnsureRunning(); // it may have ended while the question stood
        cleaning.Stop();
        workspace.Did(step, session.Address);
        return new { machine = session.Address, cleaning = Cleaning(cleaning) };
    });

    private static object? Cleaning(BedCleaning cleaning) => !cleaning.IsRunning ? null : new
    {
        phase = cleaning.Phase,
        pass = cleaning.Pass,
        passes = cleaning.Passes,
        pauses_program = cleaning.PausesJob,
    };
}
