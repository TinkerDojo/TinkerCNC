using TinkerCNC.Host;

namespace TinkerCNC.Web.Services;

/// <summary>
/// What a page and the frame around it tell each other, for this browser tab (one instance per circuit): which side
/// panel is open, and that the settings are wanted. The frame (MainLayout) draws the panel's place and the settings;
/// a page brings its panels along (SidePanels) and anything may ask for the settings.
/// </summary>
public sealed class Frame
{
    /// <summary>The panel of the frame itself: the notifications of all machines, there on every page.</summary>
    public const string Notifications = "notifications";

    /// <summary>
    /// The browser is used with a finger: a dialog then does not put the cursor into its first field, which would
    /// bring up the keyboard over it. Known once the frame has asked the page.
    /// </summary>
    public bool Touch { get; set; }

    /// <summary>
    /// The machine whose page is open, or null on every other page. Its notifications come first in the list of all
    /// machines', and are listed also while it is not connected.
    /// </summary>
    public MachineSession? Machine { get; private set; }

    /// <summary>The key of the side panel that is open, or null.</summary>
    public string? Panel { get; private set; }

    /// <summary>
    /// The panel of a page that was open when the page was left (or when the tab was loaded anew): it opens again when
    /// a page brings a panel of that key. Closing a panel by hand forgets it.
    /// </summary>
    public string? Wanted { get; private set; }

    /// <summary>Raised when another panel opened, the open one closed, or another machine's page is open.</summary>
    public event Action? Changed;

    /// <summary>The part of the settings that was open last in this tab: where they open again.</summary>
    public string? SettingsPart { get; set; }

    /// <summary>Raised when the settings are wanted, with the part to show (null: where they were left).</summary>
    public event Action<string?>? SettingsWanted;

    /// <summary>Opens the panel of that key, or closes the open one (null). The user's own step: it is what is kept.</summary>
    public void Show(string? key)
    {
        Wanted = key == Notifications ? Wanted : key;
        Set(key);
    }

    public void Toggle(string key) => Show(Panel == key ? null : key);

    private readonly List<string> _offered = []; // the panels the page has brought, twice while one page follows another

    /// <summary>A page comes with a panel of that key: it opens if it was open when its page was last left.</summary>
    public void Offer(string key)
    {
        _offered.Add(key);
        if (Wanted == key && Panel is null) Set(key);
    }

    /// <summary>
    /// A page leaves and takes its panels along: an open one closes, and is remembered for the next time. From one
    /// machine's page to another's, the next page has brought the same panel by then, and it stays open.
    /// </summary>
    public void Withdraw(IReadOnlyCollection<string> keys)
    {
        foreach (var key in keys) _offered.Remove(key);
        if (Panel is { } open && keys.Contains(open) && !_offered.Contains(open)) Set(null);
    }

    /// <summary>What was open when the tab was last loaded, as the browser kept it.</summary>
    public void Recall(string? key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (key == Notifications) Set(key);
        else Wanted = key;
    }

    public void OpenSettings(string? part = null) => SettingsWanted?.Invoke(part);

    private bool _onArrival;
    private string? _partOnArrival;

    /// <summary>
    /// The settings are wanted once the page that is being gone to is there: a dialog opened before the move would
    /// be closed by it. For an address that only stands for the settings and leads on to a page.
    /// </summary>
    public void OpenSettingsOnArrival(string? part)
    {
        _onArrival = true;
        _partOnArrival = part;
    }

    /// <summary>Whether the settings were asked for the page now arrived at, and at which part. Answers once.</summary>
    public bool SettingsOnArrival(out string? part)
    {
        part = _partOnArrival;
        var asked = _onArrival;
        _onArrival = false;
        _partOnArrival = null;
        return asked;
    }

    /// <summary>A machine's page is open (or, with null, no longer).</summary>
    public void Watch(MachineSession? machine)
    {
        if (ReferenceEquals(Machine, machine)) return;
        Machine = machine;
        Changed?.Invoke();
    }

    private void Set(string? key)
    {
        if (Panel == key) return;
        Panel = key;
        Changed?.Invoke();
    }
}
