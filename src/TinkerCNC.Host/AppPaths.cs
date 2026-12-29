using TinkerCNC.Storage;

namespace TinkerCNC.Host;

/// <summary>
/// Where the app keeps its data. Everything lives in the per-user data folder (<see cref="UserDataFolders"/>), never
/// next to the app: an installed app's folder is replaced by every update. Each location can be overridden in the
/// <c>TinkerCNC</c> configuration section.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(IConfiguration config, IHostEnvironment env)
    {
        string Setting(string key, string fallback) => config[$"TinkerCNC:{key}"] is { Length: > 0 } value ? value : fallback;

        DataDirectory = Setting("DataDirectory", UserDataFolders.TinkerCNC);
        HistoryDatabase = Setting("HistoryDatabasePath", Path.Combine(DataDirectory, "tinkercnc.db"));
        GCodeCache = Setting("GCodeCacheDirectory", Path.Combine(DataDirectory, "gcode"));
        SetupFiles = Setting("SetupFilesDirectory", Path.Combine(DataDirectory, "programs"));
        QueuedFiles = Setting("QueuedFilesDirectory", Path.Combine(DataDirectory, "queue"));
        Uploads = Path.Combine(DataDirectory, "uploads");
        Recordings = Setting("RecordingsDirectory", Path.Combine(DataDirectory, "recordings"));
        ManualMachines = Setting("ManualMachinesPath", Path.Combine(DataDirectory, "machines.json"));
        JobOptions = Setting("JobOptionsPath", Path.Combine(DataDirectory, "job-options.json"));
        LegacyManualMachines = Path.Combine(env.ContentRootPath, "App_Data", "machines.json");
    }

    public string DataDirectory { get; }

    /// <summary>The app's SQLite database: measured operation times, setups with their files, the job queues.</summary>
    public string HistoryDatabase { get; }

    /// <summary>Programs downloaded from machines, by MD5.</summary>
    public string GCodeCache { get; }

    /// <summary>The G-code files of the setups; the database refers to them by file name only.</summary>
    public string SetupFiles { get; }

    /// <summary>
    /// What a browser sent, for as long as the tool it is for reads it; emptied when the app starts. Only the dashboard
    /// writes here, so a tool reads a file in it whatever it is called.
    /// </summary>
    public string Uploads { get; }

    /// <summary>Files queued for one run on a machine, removed once their entry is done.</summary>
    public string QueuedFiles { get; }

    /// <summary>Camera recordings (.mp4) and snapshots.</summary>
    public string Recordings { get; }

    /// <summary>Machines added by hand (JSON).</summary>
    public string ManualMachines { get; }

    /// <summary>The options last used to start a program, per machine (JSON).</summary>
    public string JobOptions { get; }

    /// <summary>Where earlier versions kept the manual machines (next to the app); copied over once.</summary>
    public string LegacyManualMachines { get; }
}
