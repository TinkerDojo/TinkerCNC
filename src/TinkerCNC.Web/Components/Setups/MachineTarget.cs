using TinkerCNC.Host;
using TinkerCNC.Programs;
using TinkerCNC.Web.Components.Layout;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>A connected machine that a setup's files are opened and queued on from the setups pages.</summary>
public sealed record MachineTarget(MachineSession Session, JobControl Control, JobQueue Queue)
{
    public string Name => Session.Name;

    /// <summary>Its page, at the Job card.</summary>
    public string JobLink => NavSidebar.MachineLink(Session.Address) + "#" + JobAnchor;

    /// <summary>The id of the Job card on a machine's page.</summary>
    public const string JobAnchor = "job";

    public bool HasLoaded(Setup setup) => Control.Setup?.Id == setup.Id;

    public bool HasLoaded(SetupFile file) => Control.SetupFile?.Id == file.Id;
}

/// <summary>The connected machines as targets, and the one chosen among them.</summary>
public sealed class MachineTargets(MachineSessionManager sessions, JobControls controls, JobQueues queues)
{
    public IReadOnlyList<MachineTarget> All =>
        sessions.Connected.Select(s => new MachineTarget(s, controls.Get(s), queues.Get(s))).ToList();

    /// <summary>The machine with that address while it is connected, otherwise the first connected one; null without any.</summary>
    public MachineTarget? Pick(string? address)
    {
        var all = All;
        return all.FirstOrDefault(m => string.Equals(m.Session.Address, address, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
    }
}
