using TinkerCNC.Localization;

namespace TinkerCNC.Host;

/// <summary>
/// Puts a machine back into a known state after a job was given up, so nothing of that job is left in it:
/// <list type="number">
/// <item>reset (Ctrl-X): the firmware halts, drops the moves and commands it still held, and locks itself in an alarm
/// ("ALARM: Abort during cycle");</item>
/// <item>unlock (<c>$X</c>) clears that alarm;</item>
/// <item>home (<c>$H</c>): all axes go to their switches, so the positions are the machine's own again.</item>
/// </list>
/// Each step is sent once the one before shows in the status reports.
/// </summary>
public static class MachineReset
{
    /// <summary>How long a step may take to show in the status reports.</summary>
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(5);

    private const string Locked = "Alarm";

    /// <exception cref="LocalizedException">The machine stayed locked after the unlock: it was not homed.</exception>
    public static async Task RunAsync(MachineSession session)
    {
        await session.ResetAsync();
        await ShowsAsync(session, status => JobSuspension.HasState(status, Locked)); // a machine that does not lock itself goes on after the wait
        await session.UnlockAsync();
        if (!await ShowsAsync(session, status => !JobSuspension.HasState(status, Locked)))
            throw new LocalizedException(HostTexts.Of("Machine.StillLocked", MachineSession.StateOf(session.Status)));
        await session.HomeAsync();
    }

    private static async Task<bool> ShowsAsync(MachineSession session, Func<StatusReport, bool> condition)
    {
        try
        {
            await session.WaitForStatusAsync(condition, StepTimeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
