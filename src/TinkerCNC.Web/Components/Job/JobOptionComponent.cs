using TinkerCNC.Localization;

namespace TinkerCNC.Web.Components.Job;

/// <summary>
/// A row of the start options. Every change goes through the tool an AI uses, with only the option that was changed:
/// what somebody else changes at the same time stays.
/// </summary>
public abstract class JobOptionComponent : JobControlComponent
{
    private readonly ActionRunner _runner = new();

    /// <summary>Why the last change was not taken; null when it was.</summary>
    protected Text? Refused => _runner.Error;

    /// <param name="options">The options that change, under the names the tool has for them.</param>
    protected Task ChangeAsync(object options) =>
        _runner.RunAsync(() => Dashboard.Call("set_job_options", new { machine = Session.Address, options }));

    protected Task CenterZProbeAsync() => _runner.RunAsync(() => Dashboard.Call("center_z_probe", new { machine = Session.Address }));
}
