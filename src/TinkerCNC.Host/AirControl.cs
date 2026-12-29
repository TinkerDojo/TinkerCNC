namespace TinkerCNC.Host;

/// <summary>
/// Switches a machine's air on and off. Which output that is depends on the machine (<see cref="MachineTypes"/>,
/// recognised by its travel): compressed air on most machines, the spindle blower on compact machines. Until the travel is
/// known the air can't be used, as a wrong guess would silently do nothing. The state is what was last sent: the
/// regular status report does not include it. Cleaning the bed with the air on is <see cref="BedCleaning"/>.
/// </summary>
public sealed class AirControl(MachineSession session)
{
    // Continuous air only while nothing moves under program control.
    private static readonly string[] SwitchOnStates = ["Idle", JobSuspension.SuspendedState];

    /// <summary>The output that was switched on, so the same one is switched off.</summary>
    private IAirOutput? _onOutput;

    public bool IsOn => _onOutput is not null;

    /// <summary>This machine's air output, or null while its travel is unknown.</summary>
    public IAirOutput? Output => session.Limits.Travel is { } travel ? MachineTypes.AirFor(travel) : null;

    public static bool CanSwitchOnIn(StatusReport? status) =>
        SwitchOnStates.Any(s => JobSuspension.HasState(status, s)) && !MachineSession.IsIdleInProgram(status);

    /// <summary>
    /// Switches the air on by hand: only while nothing moves under program control, and not into a bed cleaning, which
    /// switches the air itself (<see cref="OnAsync"/>).
    /// </summary>
    public Task SwitchOnAsync()
    {
        EnsureCanSwitchOn();
        return OnAsync();
    }

    /// <summary>Refuses what <see cref="SwitchOnAsync"/> refuses, for a step that asks the user first.</summary>
    public void EnsureCanSwitchOn()
    {
        EnsureNotCleaning();
        if (IsOn) throw new LocalizedException(HostTexts.Of("Air.OnAlready"));
        RequireOutput();
        if (!CanSwitchOnIn(session.Status)) throw new LocalizedException(HostTexts.Of("Air.NotInState", MachineSession.NotFreeState(session.Status)));
    }

    /// <summary>Switches off by hand what was switched on here; the air of a running program is the program's.</summary>
    public Task SwitchOffAsync()
    {
        EnsureNotCleaning();
        return IsOn ? OffAsync() : throw new LocalizedException(HostTexts.Of("Air.OffAlready"));
    }

    private void EnsureNotCleaning()
    {
        if (session.BedCleaning.IsRunning) throw new LocalizedException(HostTexts.Of("Air.Cleaning"));
    }

    private IAirOutput RequireOutput() => Output ?? throw new LocalizedException(session.Limits.Error ?? HostTexts.Of("Air.TypeUnknown"));

    public async Task OnAsync()
    {
        var output = RequireOutput();
        await session.SendAsync(output.OnCommand);
        SetOn(output);
    }

    public async Task OffAsync()
    {
        var output = _onOutput ?? Output ?? MachineTypes.DefaultAir;
        await session.SendAsync(output.OffCommand);
        SetOn(null);
    }

    /// <summary>Switches the air off if it is on; failures are noted, not thrown (cleanup paths).</summary>
    internal async Task OffIfOnAsync()
    {
        if (!IsOn) return;
        try { await OffAsync(); }
        catch (Exception ex) { session.Note($"Could not switch the air off: {ex.Message}"); }
    }

    private void SetOn(IAirOutput? output)
    {
        _onOutput = output;
        session.NotifyChanged();
    }
}
