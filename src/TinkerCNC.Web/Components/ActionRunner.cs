using TinkerCNC.Localization;

namespace TinkerCNC.Web.Components;

/// <summary>
/// Runs a UI action and keeps its error (as a text for people) for display instead of throwing into the circuit.
/// While an action runs, <see cref="Busy"/> tells its button to show that; the result tells the caller whether there
/// is something to confirm.
/// </summary>
public sealed class ActionRunner
{
    private int _running;
    private object? _key;

    public Text? Error { get; private set; }

    /// <summary>Whether an action is running.</summary>
    public bool Busy => _running > 0;

    /// <summary>Whether the action started with that key is running (one runner serving several buttons).</summary>
    public bool IsBusy(object key) => Busy && Equals(_key, key);

    /// <returns>Whether the action went through; otherwise <see cref="Error"/> says why not.</returns>
    public async Task<bool> RunAsync(Func<Task> action, object? key = null)
    {
        Error = null;
        _key = key;
        _running++;
        try
        {
            await action();
            return true;
        }
        catch (Exception ex)
        {
            Error = Text.Of(ex);
            return false;
        }
        finally
        {
            _running--;
        }
    }

    /// <returns>Whether the action went through; otherwise <see cref="Error"/> says why not.</returns>
    public bool Run(Action action)
    {
        Error = null;
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Error = Text.Of(ex);
            return false;
        }
    }

    public void Clear() => Error = null;
}
