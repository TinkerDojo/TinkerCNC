using TinkerCNC.Localization;

namespace TinkerCNC.Web.Services;

/// <summary>A short confirmation shown for a few seconds.</summary>
public sealed record Toast(long Id, Text Text);

/// <summary>
/// Confirmations of what the person just did, for this browser tab (one instance per circuit): a click that changes
/// nothing else on the screen (saved, loaded, queued) still answers. They go away by themselves; errors do not belong
/// here, they stay where the action was until they are read.
/// </summary>
public sealed class Toasts
{
    /// <summary>How long a confirmation stays.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);

    /// <summary>The most kept at once; older ones make room.</summary>
    private const int Most = 3;

    private readonly Lock _lock = new();
    private readonly List<Toast> _items = [];
    private long _lastId;

    /// <summary>Raised when one was added or went away, from any thread.</summary>
    public event Action? Changed;

    public IReadOnlyList<Toast> Items
    {
        get { lock (_lock) return [.. _items]; }
    }

    /// <summary>Confirms something that was done.</summary>
    public void Done(Text text)
    {
        Toast toast;
        lock (_lock)
        {
            toast = new Toast(++_lastId, text);
            _items.Add(toast);
            if (_items.Count > Most) _items.RemoveAt(0);
        }
        Changed?.Invoke();
        _ = ExpireAsync(toast);
    }

    public void Dismiss(Toast toast)
    {
        lock (_lock)
        {
            if (!_items.Remove(toast)) return;
        }
        Changed?.Invoke();
    }

    private async Task ExpireAsync(Toast toast)
    {
        await Task.Delay(Lifetime);
        Dismiss(toast);
    }
}
