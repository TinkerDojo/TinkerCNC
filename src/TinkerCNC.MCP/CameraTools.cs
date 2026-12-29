namespace TinkerCNC.MCP;

/// <summary>A machine's camera: its live picture, snapshots, and what is recorded of it.</summary>
[McpServerToolType]
public sealed class CameraTools(Workspace workspace, CameraService camera, RecordingStore store, JobControls jobs)
{
    /// <summary>The most recordings one answer lists.</summary>
    private const int MostListed = 200;

    [McpServerTool(Name = "get_camera", Title = "Read the camera's state", ReadOnly = true, OpenWorld = false)]
    [Description("Says what a machine's camera is doing: whether it is on and sends pictures, how many a second, what is wrong if it does not, the recording that is running (its file, since when, how many frames), and whether a time-lapse of the job is being recorded. The camera works also while the app is not connected to the machine. Changes nothing; get_camera_picture shows the picture itself.")]
    public Task<CallToolResult> GetCamera(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Camera"), session.Address);
        return Answer(session);
    });

    [McpServerTool(Name = "get_camera_picture", Title = "Look at the camera's picture", ReadOnly = true, OpenWorld = false)]
    [Description("Returns the current picture of a machine's camera as an image you can look at: the inside of the machine as it is now, with the bed, what is clamped on it and the head, as far as the camera sees them. The camera must be on (start_camera; the first picture takes a second or two). age_seconds says how old the picture is: when the camera lost its connection, it is the last one that came. A picture shows neither depth nor force: whether something is clamped firmly is still the user's to check. Saves nothing.")]
    public Task<CallToolResult> GetCameraPicture(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.CameraPicture"), session.Address);
        var frame = camera.RequireFrame(session.Host);
        return Workspace.Picture(CameraAnswers.Picture(session, camera.Get(session.Host), frame), frame, FrameHub.ContentTypeOf(frame));
    });

    [OwnStep("Asks the camera for its pictures; nothing on the machine moves or is switched on beside it.")]
    [McpServerTool(Name = "start_camera", Title = "Start the camera", Destructive = false, OpenWorld = false)]
    [Description("Switches the live picture of a machine's camera on, for every open dashboard. It is on until somebody stops it, and connects again by itself when it is interrupted. The first picture takes a second or two: get_camera says whether it came. A camera that is on already stays as it is. Records nothing and moves nothing.")]
    public Task<CallToolResult> StartCamera(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        if (!camera.Get(session.Host).Running)
        {
            camera.Start(session.Host);
            workspace.Did(McpTexts.Of("Did.StartCamera"), session.Address);
        }
        return Answer(session);
    });

    [OwnStep("Ends the live picture; a recording that runs is completed and kept, and the machine goes on as it was.")]
    [McpServerTool(Name = "stop_camera", Title = "Stop the camera", Destructive = false, OpenWorld = false)]
    [Description("Switches the live picture of a machine's camera off, for every open dashboard. A recording that runs, also the time-lapse of a running job, ends with it: its file is completed and kept, and saved names it. The machine and its job go on as they were.")]
    public Task<CallToolResult> StopCamera(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var wasRunning = camera.Get(session.Host).Running;
        string? path = null;
        try
        {
            path = await camera.StopRecordingAsync(session.Host);
        }
        finally
        {
            camera.Stop(session.Host); // also when the recording could not be completed
        }
        if (wasRunning) workspace.Did(McpTexts.Of("Did.StopCamera"), session.Address);
        return new { machine = session.Address, running = false, saved = Path.GetFileName(path) };
    });

    [OwnStep("Keeps the picture that is there in a file; nothing on the machine changes.")]
    [McpServerTool(Name = "save_snapshot", Title = "Save a snapshot", Destructive = false, OpenWorld = false)]
    [Description("Saves the current picture of a machine's camera as an image file among the recordings, where the user finds it. The camera must be on. To look at the picture yourself, use get_camera_picture: it saves nothing.")]
    public Task<CallToolResult> SaveSnapshot(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        camera.RequireFrame(session.Host);
        var saved = Path.GetFileName(camera.SaveSnapshot(session.Host, session.Name));
        workspace.Did(McpTexts.Of("Did.SaveSnapshot"), session.Address);
        return new { machine = session.Address, saved };
    });

    [OwnStep("Writes the camera's pictures to a file; nothing on the machine changes.")]
    [McpServerTool(Name = "start_recording", Title = "Start a recording", Destructive = false, OpenWorld = false)]
    [Description("Starts recording a machine's camera into a video file (MP4), and switches the camera on if it is off. It runs until stop_recording. A recording that runs already is kept as it is (started is then false). While it runs, the time-lapse of a job that is started is not recorded: a job's own time-lapse is a start option of the job (timelapse), not this tool.")]
    public Task<CallToolResult> StartRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var started = !camera.Get(session.Host).IsRecording;
        var path = camera.StartRecording(session.Host, session.Name);
        if (started) workspace.Did(McpTexts.Of("Did.StartRecording"), session.Address);
        return new { machine = session.Address, started, file = Path.GetFileName(path) };
    });

    [OwnStep("Completes the file of a recording and keeps it; nothing on the machine changes.")]
    [McpServerTool(Name = "stop_recording", Title = "Stop the recording", Destructive = false, OpenWorld = false)]
    [Description("Ends the recording of a machine's camera, completes its file and names it (saved). That is also how the time-lapse of a running job is ended early. saved is missing when no picture came while it ran; stopped is false when nothing was being recorded. The camera stays on.")]
    public Task<CallToolResult> StopRecording(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var feed = camera.Get(session.Host);
        var stopped = feed.IsRecording;
        var path = await camera.StopRecordingAsync(session.Host);
        if (stopped) workspace.Did(McpTexts.Of("Did.StopRecording"), session.Address);
        return new
        {
            machine = session.Address,
            stopped,
            saved = Path.GetFileName(path),
            problem = stopped && path is null ? feed.LastError?.ToString() : null,
        };
    });

    [McpServerTool(Name = "list_recordings", Title = "List the recordings", ReadOnly = true, OpenWorld = false)]
    [Description("Lists what the cameras of all machines recorded and TinkerCNC keeps, newest first: videos, time-lapses of jobs and snapshots, each with the name of its file, its size, when it was taken, and the machine (for a time-lapse the program instead: its file does not say which machine). link is where the dashboard shows it, below the dashboard's own address. A recording that still runs is not among them (get_camera names it), nor are those stored on a machine itself.")]
    public Task<CallToolResult> ListRecordings(
        [Description("How many to list at most, from 1 to 200.")] int limit = 20,
        [Description("Only one kind: video, timelapse or snapshot. Leave out for all.")] RecordingType? kind = null) => workspace.Run(() =>
    {
        workspace.Looking(McpTexts.Of("Looking.Recordings"));
        var all = store.List().Where(r => kind is null || r.Type == kind).ToList();
        return new
        {
            total = all.Count,
            recordings = all.Take(Math.Clamp(limit, 1, MostListed)).Select(CameraAnswers.Recording).ToList(),
        };
    });

    private object Answer(MachineSession session) =>
        CameraAnswers.Camera(session, camera.Get(session.Host), jobs.Get(session).Timelapse);
}
