using TinkerCNC.Host.Notifications;

namespace TinkerCNC.MCP;

/// <summary>What the machines reported and what they wait for: an alarm, a tool to change, the queue's go.</summary>
[McpServerToolType]
public sealed class NotificationTools(Workspace workspace, NotificationCenter center, MachineDirectory directory, MachineSessionManager sessions)
{
    [McpServerTool(Name = "list_notifications", Title = "List the notifications", ReadOnly = true, OpenWorld = false)]
    [Description("Lists what the machines reported since TinkerCNC was started, newest first for each machine: an alarm, a tool to insert, a queued job that waits for its go, a queue that stopped. open says whether it still waits; one that does not says how it was resolved. actions are the answers an open one takes, by number, for answer_notification; one without actions is only to be read. Answers nothing.")]
    public Task<CallToolResult> ListNotifications(
        [Description("The machine, by address or name. Leave out for all machines.")] string? machine = null,
        [Description("True lists only those that still wait for an answer.")] bool open_only = false) => workspace.Run(() =>
    {
        var asked = machine is null ? All() : [workspace.Machine(machine)];
        workspace.Looking(McpTexts.Of("Looking.Notifications"), machine is null ? null : asked[0].Address);
        return new
        {
            notifications = asked
                .SelectMany(session => center.Get(session).Items.Where(n => n.IsOpen || !open_only).Select(n => CameraAnswers.Notification(session, n)))
                .ToList(),
        };
    });

    [UserStep]
    [McpServerTool(Name = "answer_notification", Title = "Answer a notification", Destructive = false, OpenWorld = false)]
    [Description("Answers what a machine waits for with one of the notification's actions: confirms that the tool was inserted, unlocks an alarm, gives a queued job its go. The machine can go on at once, move and cut. The user must have done what the notification asks for (the tool is in the spindle, the piece in its place). To put a notification away without answering the machine, use dismiss_notification." + UserStepAttribute.Note)]
    public Task<CallToolResult> AnswerNotification(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the notification, as list_notifications gives it.")] string notification,
        [Description("Which of the notification's actions, by its number in list_notifications, counting from 1.")] int action,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        var notifications = center.Get(session);
        var asked = Find(session, notification);
        MachineNotifications.RequireOpen(asked);
        var answer = asked.Actions.ElementAtOrDefault(action - 1)
            ?? throw new LocalizedException(asked.Actions.Count == 0
                ? McpTexts.Of("Notification.OnlyToRead", asked.Title)
                : McpTexts.Of("Notification.NoSuchAction", asked.Title, action, asked.Actions.Count));
        var step = McpTexts.Of("Did.AnswerNotification", asked.Title, answer.Label);
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [asked.Message, McpTexts.Of("Ask.AnswerNotification", answer.Label)]);
        await notifications.ExecuteAsync(asked, answer); // refuses it when it was answered while the user was asked
        workspace.Did(step, session.Address);
        return new { machine = session.Address, notification = asked.Id.ToString("N"), answered = answer.Label.ToString(), resolution = asked.Resolution?.ToString() };
    });

    // The user's where it takes an answer away: one that still waits with actions can no longer be answered from the
    // list afterwards, while the machine goes on waiting. One that is only to be read is put away without asking.
    [UserStep]
    [McpServerTool(Name = "dismiss_notification", Title = "Dismiss a notification", Destructive = false, OpenWorld = false)]
    [Description("Puts a notification away without answering the machine. It stays in the list as dismissed until clear_notifications. Sends nothing to the machine. One that is only to be read is put away at once: use it for what the user has read. One that still waits with actions (a tool to insert, an alarm, a job's go) can no longer be answered from the list afterwards, while the machine goes on waiting. What follows holds for such a one." + UserStepAttribute.Note)]
    public Task<CallToolResult> DismissNotification(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the notification, as list_notifications gives it.")] string notification,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var asked = Find(session, notification);
        var dismissed = asked.IsOpen;
        var step = McpTexts.Of("Did.DismissNotification", asked.Title);
        if (dismissed && asked.Actions.Count > 0)
            await workspace.ConfirmAsync(step, stop, session.Address, wording: [asked.Message, McpTexts.Of("Ask.DismissNotification")]);
        else
            workspace.NothingToAsk();
        dismissed = asked.IsOpen; // it may have been answered while the user was asked
        center.Get(session).Dismiss(asked);
        if (dismissed) workspace.Did(step, session.Address);
        return new { machine = session.Address, notification = asked.Id.ToString("N"), dismissed, resolution = asked.Resolution?.ToString() };
    });

    [OwnStep("Takes only notifications out of the list that were answered, dismissed or settled by the machine.")]
    [McpServerTool(Name = "clear_notifications", Title = "Remove answered notifications", Destructive = true, OpenWorld = false)]
    [Description("Takes the notifications of a machine that no longer wait for anything (answered, dismissed, or settled at the machine) out of the list. Those that are still open stay. Sends nothing to the machine.")]
    public Task<CallToolResult> ClearNotifications(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var notifications = center.Get(session);
        var removed = notifications.Items.Count(n => !n.IsOpen);
        notifications.ClearResolved();
        if (removed > 0) workspace.Did(McpTexts.Of("Did.ClearNotifications"), session.Address);
        return new { machine = session.Address, removed, open = notifications.OpenCount };
    });

    // The connected machines, and those of the list that were connected before: what they reported is still there.
    private List<MachineSession> All() =>
        sessions.Connected
            .Concat(directory.All.Select(e => e.Address is { } address ? sessions.Find(address) : null).OfType<MachineSession>())
            .Distinct().ToList();

    private IMachineNotification Find(MachineSession session, string notification) =>
        (Guid.TryParse(notification, out var id) ? center.Get(session).Items.FirstOrDefault(n => n.Id == id) : null)
        ?? throw new LocalizedException(McpTexts.Of("Notification.Unknown", notification, session.Name));
}
