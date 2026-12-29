using TinkerCNC.Video;

namespace TinkerCNC.MCP;

/// <summary>
/// Plays the recordings a machine keeps on its own card. There is one player for each machine, shared by every
/// dashboard and an AI: the machine shows a recording to one viewer at a time.
/// </summary>
[McpServerToolType]
public sealed class MachineRecordingTools(Workspace workspace, TimelapseService timelapses, FrameHub frames)
{
    [McpServerTool(Name = "get_machine_recording", Title = "Look at the machine's recording", ReadOnly = true, OpenWorld = false)]
    [Description("Says which recording stored on the machine is open, whether it plays, is paused or ended, and how far it is, and shows the frame it is at as an image you can look at. It shows a recording, not the machine as it is now (that is get_camera_picture). Changes nothing.")]
    public Task<CallToolResult> GetMachineRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.MachineRecording"), session.Address);
        var player = timelapses.Get(session.Host);
        var about = CameraAnswers.Player(session, player);
        // The last frame of a recording that was closed is still there: it is not shown for the next one.
        var frame = player is { State: not TimelapseState.Idle, FramesReceived: > 0 } ? frames.Latest(TimelapseService.SourceIdFor(session.Host)) : null;
        return frame is null ? about : Workspace.Picture(about, frame, FrameHub.ContentTypeOf(frame));
    });

    [OwnStep("Plays a file the machine has recorded; nothing on the machine moves.")]
    [McpServerTool(Name = "open_machine_recording", Title = "Play a recording of the machine", Destructive = false, OpenWorld = false)]
    [Description("Opens a time-lapse the machine itself recorded and keeps on its card, and plays it from its start in the dashboard. It takes the place of a recording that is paused or over; while one plays it is refused. Another program that is playing a recording of this machine may lose it. The machine answers a moment later: get_machine_recording says whether it was found. What TinkerCNC recorded is not here but in list_recordings.")]
    public Task<CallToolResult> OpenMachineRecording(
        [Description("The machine, by address or name.")] string machine,
        [Description("The path of the recording on the machine, beginning with /sd/.")] string path) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await timelapses.OpenAsync(session.Host, path);
        workspace.Did(McpTexts.Of("Did.OpenMachineRecording", path.Trim()), session.Address);
        return Answer(session);
    });

    [OwnStep("Pauses the playing of a recording; the machine's job is not touched.")]
    [McpServerTool(Name = "pause_machine_recording", Title = "Pause the machine's recording", Destructive = false, OpenWorld = false)]
    [Description("Pauses the recording of the machine that plays (open_machine_recording). It is about watching the recording only: the machine's job is not paused.")]
    public Task<CallToolResult> PauseMachineRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await timelapses.PauseAsync(session.Host);
        workspace.Did(McpTexts.Of("Did.PauseMachineRecording"), session.Address);
        return Answer(session);
    });

    [OwnStep("Lets the playing of a recording go on; the machine's job is not touched.")]
    [McpServerTool(Name = "resume_machine_recording", Title = "Resume the machine's recording", Destructive = false, OpenWorld = false)]
    [Description("Lets a paused recording of the machine play on. It is about watching the recording only: nothing on the machine moves and its job is not resumed. One that ended plays again with seek_machine_recording at position 0.")]
    public Task<CallToolResult> ResumeMachineRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await timelapses.ResumeAsync(session.Host);
        workspace.Did(McpTexts.Of("Did.ResumeMachineRecording"), session.Address);
        return Answer(session);
    });

    [OwnStep("Moves to another place in a recording that is being watched; the machine itself does not move.")]
    [McpServerTool(Name = "seek_machine_recording", Title = "Go to a place in the machine's recording", Destructive = false, OpenWorld = false)]
    [Description("Plays the open recording of the machine from another place on; position 0 plays it again from its start. Nothing on the machine moves.")]
    public Task<CallToolResult> SeekMachineRecording(
        [Description("The machine, by address or name.")] string machine,
        [Description("Where to play from, as a share of the recording: 0 is its start, 0.5 its middle, 1 its end.")] double position) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await timelapses.Get(session.Host).SeekAsync(position);
        workspace.Did(McpTexts.Of("Did.SeekMachineRecording"), session.Address);
        return Answer(session);
    });

    [OwnStep("Ends the watching of a recording; its file stays on the machine.")]
    [McpServerTool(Name = "close_machine_recording", Title = "Close the machine's recording", Destructive = false, OpenWorld = false)]
    [Description("Closes the recording of the machine that is open, so another viewer can play one. The file stays on the machine.")]
    public Task<CallToolResult> CloseMachineRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await timelapses.Get(session.Host).StopAsync();
        workspace.Did(McpTexts.Of("Did.CloseMachineRecording"), session.Address);
        return Answer(session);
    });

    private object Answer(MachineSession session) => CameraAnswers.Player(session, timelapses.Get(session.Host));
}
