using TinkerCNC.Host;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>Finding setups by what was typed: part of the name, the notes or a file's name.</summary>
public static class SetupSearch
{
    public static bool Matches(SetupEntry entry, string typed) => entry.Matches(typed);

    /// <summary>The files whose names hold what was typed; none while nothing is typed.</summary>
    public static IEnumerable<SetupFileEntry> MatchingFiles(SetupEntry entry, string typed) => entry.FilesNamed(typed);

    /// <summary>The files the setup has now: a list that shows deleted setups brings every setup's deleted files along.</summary>
    public static IEnumerable<SetupFileEntry> FilesOf(SetupEntry entry) => entry.CurrentFiles;
}
