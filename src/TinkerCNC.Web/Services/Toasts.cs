using TinkerCNC.Localization;

namespace TinkerCNC.Web.Services;

/// <summary>
/// Confirmations of what the person just did, for this browser tab (one instance per circuit): a click that changes
/// nothing else on the screen (saved, loaded, queued) still answers. They show at the bottom of the window and go
/// away by themselves (ToastHost); errors do not belong here, they stay where the action was until they are read.
/// </summary>
public sealed class Toasts
{
    /// <summary>How long a confirmation stays.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);

    /// <summary>The most shown at once; older ones make room.</summary>
    public const int Most = 3;

    /// <summary>Raised with a confirmation to show, from any thread.</summary>
    public event Action<Text>? Said;

    /// <summary>Confirms something that was done.</summary>
    public void Done(Text text) => Said?.Invoke(text);
}
