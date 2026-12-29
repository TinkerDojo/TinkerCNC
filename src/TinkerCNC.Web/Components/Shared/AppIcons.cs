using MudBlazor;

namespace TinkerCNC.Web.Components.Shared;

/// <summary>
/// The dashboard's icons for its own things, so that a machine, a setup or the queue has the same sign on every
/// page; and the icon for a name that comes from elsewhere (a notification of the host names its icon in a word).
/// Everything else takes its icon directly from <c>Icons.Material.Outlined</c>.
/// </summary>
public static class AppIcons
{
    public const string Machine = Icons.Material.Outlined.PrecisionManufacturing;
    public const string Machines = Icons.Material.Outlined.Dns;
    public const string Setup = Icons.Material.Outlined.LibraryBooks;
    public const string Queue = Icons.Material.Outlined.PlaylistPlay;
    public const string Job = Icons.Material.Outlined.PlayCircleOutline;
    public const string Program = Icons.Material.Outlined.InsertDriveFile;
    public const string Camera = Icons.Material.Outlined.Videocam;
    public const string Toolpath = Icons.Material.Outlined.ViewInAr;
    public const string Tool = Icons.Material.Outlined.Build;
    public const string Probe = Icons.Material.Outlined.GpsFixed;
    public const string Controls = Icons.Material.Outlined.OpenWith;
    public const string Console = Icons.Material.Outlined.Terminal;
    public const string GCode = Icons.Material.Outlined.Code;
    public const string Notifications = Icons.Material.Outlined.Notifications;
    public const string Timelapse = Icons.Material.Outlined.Movie;
    public const string Connect = Icons.Material.Outlined.Power;
    public const string Disconnect = Icons.Material.Outlined.PowerOff;
    public const string Alarm = Icons.Material.Outlined.WarningAmber;

    private static readonly IReadOnlyDictionary<string, string> ByName = new Dictionary<string, string>
    {
        ["refresh"] = Icons.Material.Outlined.Refresh,
        ["plus"] = Icons.Material.Outlined.Add,
        ["search"] = Icons.Material.Outlined.Search,
        ["cnc"] = Machine,
        ["plug"] = Connect,
        ["camera"] = Camera,
        ["save"] = Icons.Material.Outlined.Save,
        ["trash"] = Icons.Material.Outlined.Delete,
        ["back"] = Icons.Material.Outlined.ArrowBack,
        ["home"] = Icons.Material.Outlined.Home,
        ["unlock"] = Icons.Material.Outlined.LockOpen,
        ["pause"] = Icons.Material.Outlined.Pause,
        ["play"] = Icons.Material.Outlined.PlayArrow,
        ["stop"] = Icons.Material.Outlined.Stop,
        ["reset"] = Icons.Material.Outlined.RestartAlt,
        ["record"] = Icons.Material.Filled.FiberManualRecord,
        ["snapshot"] = Icons.Material.Outlined.PhotoCamera,
        ["fullscreen"] = Icons.Material.Outlined.Fullscreen,
        ["terminal"] = Console,
        ["film"] = Timelapse,
        ["x"] = Icons.Material.Outlined.Close,
        ["up"] = Icons.Material.Outlined.KeyboardArrowUp,
        ["down"] = Icons.Material.Outlined.KeyboardArrowDown,
        ["left"] = Icons.Material.Outlined.KeyboardArrowLeft,
        ["right"] = Icons.Material.Outlined.KeyboardArrowRight,
        ["stopwatch"] = Icons.Material.Outlined.Timer,
        ["move"] = Controls,
        ["settings"] = Icons.Material.Outlined.Settings,
        ["code"] = GCode,
        ["tool"] = Tool,
        ["alert"] = Alarm,
        ["check"] = Icons.Material.Outlined.Check,
        ["info"] = Icons.Material.Outlined.Info,
        ["zoom-in"] = Icons.Material.Outlined.ZoomIn,
        ["zoom-out"] = Icons.Material.Outlined.ZoomOut,
        ["rotate"] = Icons.Material.Outlined.RotateRight,
        ["folder"] = Icons.Material.Outlined.Folder,
        ["upload"] = Icons.Material.Outlined.Upload,
        ["library"] = Setup,
        ["file"] = Program,
        ["pencil"] = Icons.Material.Outlined.Edit,
        ["queue"] = Queue,
    };

    /// <summary>The icon for a name given in a word; a dot for a name that is not known.</summary>
    public static string Named(string? name) => ByName.GetValueOrDefault(name ?? "", Icons.Material.Filled.FiberManualRecord);
}
