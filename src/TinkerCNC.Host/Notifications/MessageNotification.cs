namespace TinkerCNC.Host.Notifications;

/// <summary>Something to read (the queue stopped or finished, a resume measured its tool); goes away when dismissed.</summary>
/// <param name="kind">Its look: <c>info</c>, <c>action</c> (wants attention) or <c>alarm</c>.</param>
public sealed class MessageNotification(Text title, Text message, string kind, string icon) : MachineNotification
{
    public override string Icon => icon;
    public override string Kind => kind;
    public override Text Title => title;
    public override Text Message => message;
    public override IReadOnlyList<NotificationAction> Actions => [];

    protected override Text? ResolvedBy(StatusReport? status) => null;
}
