using TinkerCNC.Host.Notifications;

namespace TinkerCNC.MCP;

/// <summary>Where an AI starts: what is going on, and how the work is done well here.</summary>
[McpServerToolType]
public sealed class StartTools(
    Workspace workspace, MachineDirectory directory, MachineSessionManager sessions, NotificationCenter notifications,
    JobControls controls, JobTrackers trackers, JobQueues queues, SetupLibrary library, CameraService cameras)
{
    /// <summary>How many of the last things that happened a briefing names.</summary>
    private const int Recent = 12;

    [McpServerTool(Name = "get_briefing", Title = "Read the briefing", ReadOnly = true, OpenWorld = false)]
    [Description("The place to start: the machines and what each is doing, what they reported and nobody answered, what happened lately, who is here, which steps wait for the user's click, and the guides. Read it first, and again when you are told that TinkerCNC was started again.")]
    public Task<CallToolResult> GetBriefing() => workspace.Run(() =>
    {
        workspace.Looking(McpTexts.Of("Looking.Briefing"));
        var open = sessions.Connected.Where(s => s.State == SessionState.Connected).ToList();
        return new
        {
            app = new { name = "TinkerCNC", version = TinkerCncMcp.Version },
            machines = directory.All.Select(e => Answers.Listed(e, e.Address is null ? null : sessions.Find(e.Address))).ToList(),
            connected = open.Select(s => Answers.Status(s, notifications)).ToList(),
            work = open.Select(Work).ToList(),
            setups = library.List(includeDeleted: false).Count,
            reported = open.SelectMany(s => notifications.Get(s).Items.Where(n => n.IsOpen).Select(n => new { machine = s.Address, notification = Answers.Notification(n) })).ToList(),
            recent = Answers.Recent(workspace, Recent),
            here = Answers.Presence(workspace),
            the_users_steps = ToolRunner.All.Where(t => ToolRunner.IsUserStep(t.Name)).Select(t => t.Name).Order(StringComparer.Ordinal).ToList(),
            guides = GuideLibrary.All.Select(g => new { name = g.Name, summary = g.Summary }).ToList(),
            next = "get_machine, get_job and list_queue say more about one machine; list_setups lists the setups; get_camera_picture shows a machine's work area while its camera is on.",
        };
    });

    // What is set up and under way at a machine, in a few words: enough to know which of get_job and list_queue to read.
    private object Work(MachineSession session)
    {
        var (control, tracker, queue) = (controls.Get(session), trackers.Get(session), queues.Get(session));
        return new
        {
            machine = session.Address,
            running = tracker.IsPlaying ? tracker.File?.FileName ?? "a program" : null,
            loaded = control.Program?.Source.FileName,
            setup = control.Setup?.Name,
            queue = new
            {
                running = queue.Running,
                waits_for_the_go = queue.WaitingForGo,
                entries = queue.Listed.Count,
                jobs_waiting = QueueAnswers.JobsWaiting(queue),
            },
            bed_cleaning = session.BedCleaning.IsRunning,
            camera_on = cameras.Get(session.Host).Running,
        };
    }

    [McpServerTool(Name = "get_status", Title = "Read the app's status", ReadOnly = true, OpenWorld = false)]
    [Description("Says what this TinkerCNC is: its version, how many machines it knows and is connected to, how many tools there are, and that it reaches nothing beyond the machines on the network. Sends nothing to any machine.")]
    public Task<CallToolResult> GetStatus() => workspace.Run(() => (object)new
    {
        app = "TinkerCNC",
        version = TinkerCncMcp.Version,
        machines = directory.All.Count,
        connected = sessions.Connected.Count(s => s.State == SessionState.Connected),
        tools = ToolRunner.Names.Count,
        dashboards_open = workspace.Presence.Windows,
        goes_online = "never: it talks to the machines on the local network and to nothing else",
    });

    [McpServerTool(Name = "list_guides", Title = "List the guides", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the guides TinkerCNC brings with it: how a part of the work at a machine is done well with these tools. Each has a name and one sentence about when to read it.")]
    public Task<CallToolResult> ListGuides() => workspace.Run(() => (object)new
    {
        guides = GuideLibrary.All.Select(g => new { name = g.Name, title = g.Title, summary = g.Summary }).ToList(),
    });

    [McpServerTool(Name = "get_guide", Title = "Read a guide", ReadOnly = true, OpenWorld = false)]
    [Description("Returns one guide as Markdown: the steps, the tools to use for them and what to watch out for. Read the guide for the work you are asked to do before you start it.")]
    public Task<CallToolResult> GetGuide(
        [Description("The name of the guide, as list_guides gives it (\"running-a-job\").")] string name) => workspace.Run(() =>
    {
        var guide = GuideLibrary.Get(name);
        workspace.Looking(McpTexts.Of("Looking.Guide"));
        return new { name = guide.Name, title = guide.Title, text = guide.Text };
    });
}
