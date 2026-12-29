namespace TinkerCNC.MCP;

/// <summary>Working at the same time as the user: who is here, and what each is doing.</summary>
[McpServerToolType]
public sealed class TogetherTools(Workspace workspace)
{
    [OwnStep("Says what the caller is doing; nothing else changes.")]
    [McpServerTool(Name = "set_activity", Title = "Say what you are doing", Destructive = false, OpenWorld = false)]
    [Description("Tells the user what you are doing right now, in a few words (\"Checking the program against the machine's travel\"), and at which machine or setup. It shows beside your name in the dashboard for about a minute, or until your next step. Changes nothing else.")]
    public Task<CallToolResult> SetActivity(
        [Description("What you are doing, in a few words; at most 120 characters are shown. Leave out to say only where you are.")] string? text = null,
        [Description("The machine you are working at, by address or name. Leave out when it is none.")] string? machine = null,
        [Description("The id of the setup you are working on. Leave out when it is none.")] long? setup = null) =>
        workspace.Run(() =>
        {
            var at = machine is null ? null : workspace.Machine(machine);
            var doing = string.IsNullOrWhiteSpace(text) ? Where(at, setup) : Text.Plain(Workspace.Short(text));
            var said = workspace.Presence.Say(workspace.Actor, new Activity(doing, at?.Address, setup));
            return new { doing = said.Doing?.Text.ToString(), machine = said.Doing?.Machine, setup = said.Doing?.Setup };
        });

    // What is said of somebody who only says where they are.
    private static Text Where(MachineSession? machine, long? setup) =>
        machine is not null ? McpTexts.Of("Doing.AtMachine", machine.Name)
        : setup is not null ? McpTexts.Of("Doing.AtSetup")
        : McpTexts.Of("Doing.Around");

    [McpServerTool(Name = "get_presence", Title = "See who is here", ReadOnly = true, OpenWorld = false)]
    [Description("Says who is here right now and what each is doing: the user while a dashboard is open, and the AI that works here. Use it to see whether the user can be asked for a click (they can while a dashboard is open).")]
    public Task<CallToolResult> GetPresence() => workspace.Run(() => (object)Answers.Presence(workspace));

    [OwnStep("Takes the place of an AI again; the user asked for it, and nothing on a machine changes.")]
    [McpServerTool(Name = "join_dashboard", Title = "Come back after being sent away", Destructive = false, OpenWorld = false)]
    [Description("Takes your place in TinkerCNC again after the user sent you away. Call it only when the user asked you to go on; it is refused while another AI works here. Changes nothing on any machine.")]
    public Task<CallToolResult> JoinDashboard() => workspace.Return(() => (object)Answers.Presence(workspace));
}
