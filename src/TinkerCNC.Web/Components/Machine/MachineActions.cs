using TinkerCNC.Host;
using TinkerCNC.Localization;
using TinkerCNC.Web.Localization;
using TinkerCNC.Web.Services;

namespace TinkerCNC.Web.Components.Machine;

/// <summary>A one-click machine command shown as a tile on the dashboard.</summary>
/// <param name="Severe">Ends what the machine is doing: its tile is drawn in the colour of an error.</param>
public sealed record MachineAction(Text Label, string Icon, Text Title, Func<Dashboard, MachineSession, Task> Execute, bool Severe = false);

public static class MachineActions
{
    public static readonly IReadOnlyList<MachineAction> All =
    [
        new(Texts.Of("Machine.Control.Hold"), "pause", Texts.Of("Machine.Control.HoldTitle"), (dashboard, s) => dashboard.Call("hold_machine", new { machine = s.Address })),
        new(Texts.Of("Common.Resume"), "play", Texts.Of("Machine.Control.ResumeTitle"), (dashboard, s) => dashboard.Call("resume_machine", new { machine = s.Address })),
        new(Texts.Of("Machine.Control.Home"), "home", Texts.Of("Machine.Control.HomeTitle"), (dashboard, s) => dashboard.Call("home_machine", new { machine = s.Address })),
        new(Texts.Of("Machine.Control.Unlock"), "unlock", Texts.Of("Machine.Control.UnlockTitle"), (dashboard, s) => dashboard.Call("unlock_machine", new { machine = s.Address })),
        new(Texts.Of("Machine.Control.Reset"), "reset", Texts.Of("Machine.Control.ResetTitle"), (dashboard, s) => dashboard.Call("reset_machine", new { machine = s.Address }), Severe: true),
    ];
}
