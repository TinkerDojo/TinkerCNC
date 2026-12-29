namespace TinkerCNC.Web.Components.Machine;

/// <summary>
/// Where the machine view marks a target (machine coordinates): the place a click on the map sent the tool to, until
/// it is there, otherwise the position the Go-to inputs would move to, so that it is visible before moving.
/// </summary>
public sealed class MoveTargetPreview
{
    private double[]? _planned;

    /// <summary>The mark to show; null while the tool is not sent anywhere and nothing valid is entered.</summary>
    public double[]? Target => Moving ?? _planned;

    /// <summary>Where a click on the map sent the tool, while it is under way.</summary>
    public double[]? Moving { get; private set; }

    public event Action? Changed;

    /// <summary>What the inputs would move to; null while nothing valid is entered.</summary>
    public void Plan(double[]? target)
    {
        if (Same(_planned, target)) return;
        _planned = target;
        Changed?.Invoke();
    }

    /// <summary>A click on the map sent the tool there; null once that is over.</summary>
    public void Move(double[]? target)
    {
        if (Same(Moving, target)) return;
        Moving = target;
        Changed?.Invoke();
    }

    private static bool Same(double[]? one, double[]? other) =>
        one == other || (one is not null && other is not null && one.SequenceEqual(other));
}
