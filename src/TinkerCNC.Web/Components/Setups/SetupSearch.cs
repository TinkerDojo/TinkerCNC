using TinkerCNC.Host;

namespace TinkerCNC.Web.Components.Setups;

/// <summary>Finding setups by what was typed: part of the name, the notes or a file's name.</summary>
public static class SetupSearch
{
    public static bool Matches(SetupEntry entry, string typed)
    {
        var text = typed.Trim();
        return text.Length == 0 || Has(entry.Setup.Name, text) || Has(entry.Setup.Notes, text) || MatchingFiles(entry, text).Any();
    }

    /// <summary>The files whose names hold what was typed; none while nothing is typed.</summary>
    public static IEnumerable<SetupFileEntry> MatchingFiles(SetupEntry entry, string typed)
    {
        var text = typed.Trim();
        return text.Length == 0 ? [] : FilesOf(entry).Where(f => Has(f.File.OriginalFileName, text));
    }

    /// <summary>The files the setup has now: a list that shows deleted setups brings every setup's deleted files along.</summary>
    public static IEnumerable<SetupFileEntry> FilesOf(SetupEntry entry) => entry.Files.Where(f => !f.File.IsDeleted);

    private static bool Has(string value, string text) => value.Contains(text, StringComparison.OrdinalIgnoreCase);
}
