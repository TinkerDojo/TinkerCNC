using TinkerCNC.Storage;

namespace TinkerCNC.Queue;

/// <summary>
/// Which machines' queues still name a setup or one of its files. The database refuses to remove a setup or a file for
/// good while an entry names it, and a finished entry (<see cref="QueueEntryState.Done"/>) stays until its queue is
/// cleared; so whoever removes one looks here first, to say it in words and before anything is removed.
/// </summary>
public sealed class QueueReferences(AppDatabase database)
{
    /// <summary>The addresses of the machines with an entry that names the setup or any of its files.</summary>
    public IReadOnlyList<string> ToSetup(long setupId) => Machines("setup_id = $id OR file_id IN (SELECT id FROM setup_files WHERE setup_id = $id)", setupId);

    /// <summary>The addresses of the machines with an entry that names the file.</summary>
    public IReadOnlyList<string> ToFile(long fileId) => Machines("file_id = $id", fileId);

    private IReadOnlyList<string> Machines(string condition, long id) =>
        database.Query($"SELECT DISTINCT machine FROM queue_entries WHERE {condition} ORDER BY machine", row => row.GetString(0), ("$id", id));
}
