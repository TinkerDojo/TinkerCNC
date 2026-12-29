using TinkerCNC.Jobs;
using TinkerCNC.Programs;
using TinkerCNC.Queue;
using TinkerCNC.Storage;

namespace TinkerCNC.MCP;

/// <summary>
/// The setups: programs with the options they start with, kept for all machines. Nothing here reaches a machine; what
/// is deleted goes to a bin and only leaves that with the user's click.
/// </summary>
[McpServerToolType]
public sealed class SetupTools(
    Workspace workspace, SetupLibrary library, GCodeCache programs, MachineDirectory directory, MachineSessionManager sessions, JobControls controls,
    AppDatabase database, GivenFiles files)
{
    private readonly QueueReferences _queues = new(database);

    /// <summary>How many files a question names; the others are counted.</summary>
    private const int NamedFiles = 8;

    // ---------- reading ----------

    [McpServerTool(Name = "list_setups", Title = "List the setups", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the setups, the one used last first: each with its id, its name, its files with their ids, when it last ran and on which connected machines it is loaded. A setup is a named set of G-code files with notes and the start options they run with, kept for all machines. get_setup says more about one. Changes nothing.")]
    public Task<CallToolResult> ListSetups(
        [Description("Only setups with this text in their name, their notes or the name of one of their files; upper and lower case are the same. Leave out for all.")] string? filter = null,
        [Description("Whether to list what is in the bin too: deleted setups, and the deleted files of the others. Each then says when it was deleted.")] bool include_deleted = false,
        [Description("The most setups to list, 1 to 200. total says how many there are.")] int limit = 50) => workspace.Run(() =>
    {
        workspace.Looking(McpTexts.Of("Looking.Setups"));
        var found = library.List(include_deleted).Where(e => e.Matches(filter ?? "")).ToList();
        var loaded = Loaded();
        return new
        {
            total = found.Count,
            setups = found.Take(Math.Clamp(limit, 1, 200)).Select(e => SetupAnswers.Listed(e, OnMachines(loaded, e.Setup))).ToList(),
        };
    });

    [McpServerTool(Name = "get_setup", Title = "Read a setup", ReadOnly = true, OpenWorld = false)]
    [Description("Reads one setup: its name and notes, its files with their ids (those in the bin too, marked as deleted), the start options every file of it runs with, how often and when it was started, and on which connected machines it is loaded. Also reads a setup that is in the bin. Changes nothing.")]
    public Task<CallToolResult> GetSetup(
        [Description("The setup, by its id (list_setups gives it).")] long setup) => workspace.Run(() =>
    {
        workspace.Looking(McpTexts.Of("Looking.Setup"), setup: setup);
        library.Get(setup); // refused in words when there is none
        var entry = library.FindEntry(setup, includeDeletedFiles: true)!;
        return SetupAnswers.Whole(entry, OnMachines(Loaded(), entry.Setup));
    });

    [McpServerTool(Name = "get_setup_file", Title = "Read a setup's file", ReadOnly = true, OpenWorld = false)]
    [Description("Reads one G-code file of a setup: its size and dates, how many lines it has, the estimated time, the area its cutting moves span in work coordinates, the tools it asks for and its operations with their lines. With first_line or last_line it also returns those lines of the program, at most 500 at a time. Changes nothing.")]
    public Task<CallToolResult> GetSetupFile(
        [Description("The file, by its id (list_setups and get_setup give it).")] long file,
        [Description("The first line of the program to return, counting from 1. Leave out both to get no lines.")] int? first_line = null,
        [Description("The last line to return. Without it, as many as one answer holds.")] int? last_line = null) => workspace.Run(() =>
    {
        var found = library.GetFile(file);
        workspace.Looking(McpTexts.Of("Looking.Setup"), setup: found.SetupId);
        var entry = library.FilesOf(found.SetupId, includeDeleted: true).First(f => f.File.Id == file);
        var lines = first_line is not null || last_line is not null;
        // Facts of a file whose copy is gone are still worth reading; its lines cannot be, which is said as a refusal.
        var program = entry.FileMissing && !lines ? null : programs.AnalysisOf(library.ReadFile(found));
        return new
        {
            setup = found.SetupId,
            setup_name = library.Get(found.SetupId).Name,
            facts = SetupAnswers.File(entry),
            program = program is null ? null : SetupAnswers.Program(program),
            lines = program is null || !lines ? null : SetupAnswers.Lines(program, first_line, last_line),
        };
    });

    // ---------- setups ----------

    [OwnStep("Adds an entry to the app's library; no machine is touched, and it can be deleted again.")]
    [McpServerTool(Name = "create_setup", Title = "Create a setup", Destructive = false, OpenWorld = false)]
    [Description("Creates a setup: a name, notes and the start options its files will run with. It has no file yet (add_setup_file adds them). A name another setup has is refused. Loads nothing on any machine and starts nothing.")]
    public Task<CallToolResult> CreateSetup(
        [Description("What to call it; at most 120 characters, and no other setup may have the name.")] string name,
        [Description("Notes for whoever runs it: the stock, the material, the bits. Leave out for none.")] string? notes = null,
        [Description("The start options that differ from the defaults. Leave out to start with the defaults.")] JobOptionChanges? options = null) => workspace.Run(() =>
    {
        var created = library.Create(name, notes ?? "", Changed(new JobStartOptions(), options));
        workspace.Did(McpTexts.Of("Did.CreateSetup", created.Name), setup: created.Id);
        return new { setup = created.Id, name = created.Name, options = created.Options };
    });

    [OwnStep("Changes the words of an entry in the app's library; no machine is touched.")]
    [McpServerTool(Name = "edit_setup", Title = "Change a setup's name or notes", Destructive = false, OpenWorld = false)]
    [Description("Renames a setup, replaces its notes, or both. What is left out stays as it is; its files and start options are not touched. A name another setup has is refused, and so is a setup in the bin.")]
    public Task<CallToolResult> EditSetup(
        [Description("The setup, by its id.")] long setup,
        [Description("The new name, at most 120 characters. Leave out to keep the name.")] string? name = null,
        [Description("The new notes; they replace the old ones, and an empty text removes them. Leave out to keep the notes.")] string? notes = null) => workspace.Run(() =>
    {
        if (name is null && notes is null) throw NothingToChange();
        var before = library.Get(setup);
        var after = library.Edit(setup, name ?? before.Name, notes ?? before.Notes);
        workspace.Did(McpTexts.Of("Did.EditSetup", after.Name), setup: setup);
        return new { setup = after.Id, name = after.Name, notes = after.Notes };
    });

    [OwnStep("Prepares how a program would start; it only counts at a start, which is the user's step.")]
    [McpServerTool(Name = "set_setup_options", Title = "Change a setup's start options", Destructive = false, OpenWorld = false)]
    [Description("Changes the start options stored in a setup: where the work origin is set, probing, leveling, the machine's job options, the time-lapse. Every file of the setup runs with them from its next loading on, and the jobs of it that wait in a queue run with them too. What is left out stays as it is. Options already set for a program on a machine's Job card are not touched. Starts nothing.")]
    public Task<CallToolResult> SetSetupOptions(
        [Description("The setup, by its id.")] long setup,
        [Description("The options to change; what is left out stays as it is. get_setup answers all of them with the same names.")] JobOptionChanges options) => workspace.Run(() =>
    {
        if (options.IsEmpty) throw NothingToChange();
        var after = library.UpdateOptions(setup, Changed(library.Get(setup).Options, options));
        workspace.Did(McpTexts.Of("Did.SetSetupOptions", after.Name), setup: setup);
        return new { setup = after.Id, name = after.Name, options = after.Options };
    });

    [OwnStep("Moves an entry of the library to the bin, from where restore_setup brings it back with everything.")]
    [McpServerTool(Name = "delete_setup", Title = "Delete a setup (to the bin)", Destructive = true, OpenWorld = false)]
    [Description("Moves a setup with its files to the bin and frees its name. Nothing is lost: restore_setup brings it back. Jobs of it that wait in a queue fail when their turn comes while it is in the bin. A program of it that is loaded or running on a machine stays there.")]
    public Task<CallToolResult> DeleteSetup(
        [Description("The setup, by its id.")] long setup) => workspace.Run(() =>
    {
        library.Delete(setup);
        var deleted = library.Get(setup);
        workspace.Did(McpTexts.Of("Did.DeleteSetup", deleted.Name), setup: setup);
        return new { setup, name = deleted.Name, deleted = deleted.DeletedUtc };
    });

    [OwnStep("Brings an entry of the library back from the bin; no machine is touched.")]
    [McpServerTool(Name = "restore_setup", Title = "Restore a setup from the bin", Destructive = false, OpenWorld = false)]
    [Description("Brings a deleted setup back from the bin, with its notes, options and the files it had (files that were deleted on their own stay in the bin). When another setup has taken its name meanwhile it is refused: give another name then.")]
    public Task<CallToolResult> RestoreSetup(
        [Description("The setup, by its id (list_setups with include_deleted gives it).")] long setup,
        [Description("Another name to bring it back under. Leave out for the name it had.")] string? name = null) => workspace.Run(() =>
    {
        var restored = library.Restore(setup, name);
        workspace.Did(McpTexts.Of("Did.RestoreSetup", restored.Name), setup: setup);
        return new { setup, name = restored.Name };
    });

    [UserStep]
    [McpServerTool(Name = "delete_setup_forever", Title = "Delete a setup for good", Destructive = true, OpenWorld = false)]
    [Description("Removes a setup that is in the bin for good: its name, notes and options, and the app's copies of all its files. Nothing brings it back. It is refused while the setup is not in the bin (delete_setup moves it there), and while the queue of a machine still holds a job of it, a finished one included. The files it was made from elsewhere on the computer are not touched." + UserStepAttribute.Note)]
    public Task<CallToolResult> DeleteSetupForever(
        [Description("The setup, by its id (list_setups with include_deleted gives it).")] long setup,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var gone = library.GetDeleted(setup);
        RequireNotQueued(gone.Name, _queues.ToSetup(setup));
        var files = library.FilesOf(setup, includeDeleted: true).Select(f => f.File.OriginalFileName).ToList();
        var step = McpTexts.Of("Did.DeleteSetupForever", gone.Name);
        await workspace.ConfirmAsync(step, stop, forGood: true, wording:
        [
            McpTexts.Of("Ask.DeleteSetupForever", gone.Name),
            .. files.Count > 0 ? [McpTexts.Count("Ask.WithFiles", files.Count, Named(files))] : Array.Empty<Text>(),
        ]);
        RequireNotQueued(gone.Name, _queues.ToSetup(setup)); // the answer can take two minutes
        library.DeleteForever(setup);
        workspace.Did(step);
        return new { deleted_for_good = gone.Name, files = files.Count };
    });

    // ---------- a setup's files ----------

    [OwnStep("Copies a file into the app's library; nothing is sent to a machine, and it can be deleted again.")]
    [McpServerTool(Name = "add_setup_file", Title = "Add a file to a setup", Destructive = false, OpenWorld = false)]
    [Description("Adds a G-code file to a setup, by its path on the computer TinkerCNC runs on. The app keeps a copy of its own; the file at the path is only read. It runs with the setup's start options. A setup can have several files of the same name. At most 100 MB. Loads and starts nothing.")]
    public Task<CallToolResult> AddSetupFile(
        [Description("The setup, by its id.")] long setup,
        [Description("The whole path of the file on the computer TinkerCNC runs on.")] string path,
        [Description("What the file is called in the setup and on the machine (\"bracket.nc\"). Leave out for the name it has at the path.")] string? name = null) => workspace.Run(() =>
    {
        var given = files.Read(path, name);
        var added = library.AddFile(setup, given.Name, given.Content);
        var owner = library.Get(setup);
        workspace.Did(McpTexts.Of("Did.AddSetupFile", added.OriginalFileName, owner.Name), setup: setup);
        return new { file = added.Id, name = added.OriginalFileName, size_bytes = given.Content.Length, setup, setup_name = owner.Name };
    });

    // The user's: the version it replaces is kept nowhere, and what waits to run this file (a queue, a Job card) runs
    // the new one from then on.
    [UserStep]
    [McpServerTool(Name = "replace_setup_file", Title = "Replace a setup's file", Destructive = false, OpenWorld = false)]
    [Description("Gives a file of a setup a new version, by the path of a file on the computer TinkerCNC runs on. The file keeps its id and its count of runs. The app's copy of the old version is removed and not kept anywhere: to keep both, use add_setup_file. Jobs of it that wait in a queue run the new version, and so does a machine's Job card that has it loaded; a job that is running is not touched." + UserStepAttribute.Note)]
    public Task<CallToolResult> ReplaceSetupFile(
        [Description("The setup's file, by its id.")] long file,
        [Description("The whole path of the new version on the computer TinkerCNC runs on.")] string path,
        [Description("What the file is called from now on. Leave out for the name the new version has at the path.")] string? name = null,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var before = library.GetActiveFile(file);
        var given = files.Read(path, name);
        var step = McpTexts.Of("Did.ReplaceSetupFile", before.OriginalFileName, given.Name);
        await workspace.ConfirmAsync(step, stop, forGood: true,
            wording: [McpTexts.Of("Ask.ReplaceSetupFile", before.OriginalFileName, library.Get(before.SetupId).Name, path)]);
        var after = library.ReplaceFile(file, given.Name, given.Content);
        workspace.Did(step, setup: after.SetupId);
        return new { file, name = after.OriginalFileName, replaced = before.OriginalFileName, size_bytes = given.Content.Length, setup = after.SetupId };
    });

    [OwnStep("Moves a file of the library to the bin, from where restore_setup_file brings it back.")]
    [McpServerTool(Name = "delete_setup_file", Title = "Delete a setup's file (to the bin)", Destructive = true, OpenWorld = false)]
    [Description("Moves one file of a setup to the bin; the setup and its other files stay. Nothing is lost: restore_setup_file brings it back. Jobs of it that wait in a queue fail when their turn comes while it is in the bin.")]
    public Task<CallToolResult> DeleteSetupFile(
        [Description("The setup's file, by its id.")] long file) => workspace.Run(() =>
    {
        library.DeleteFile(file);
        var deleted = library.GetFile(file);
        workspace.Did(McpTexts.Of("Did.DeleteSetupFile", deleted.OriginalFileName), setup: deleted.SetupId);
        return new { file, name = deleted.OriginalFileName, setup = deleted.SetupId, deleted = deleted.DeletedUtc };
    });

    [OwnStep("Brings a file of the library back from the bin; no machine is touched.")]
    [McpServerTool(Name = "restore_setup_file", Title = "Restore a setup's file from the bin", Destructive = false, OpenWorld = false)]
    [Description("Brings a deleted file of a setup back from the bin. When the setup itself is in the bin it is refused: restore the setup first.")]
    public Task<CallToolResult> RestoreSetupFile(
        [Description("The setup's file, by its id (get_setup names the deleted ones too).")] long file) => workspace.Run(() =>
    {
        var restored = library.RestoreFile(file);
        workspace.Did(McpTexts.Of("Did.RestoreSetupFile", restored.OriginalFileName), setup: restored.SetupId);
        return new { file, name = restored.OriginalFileName, setup = restored.SetupId };
    });

    [UserStep]
    [McpServerTool(Name = "delete_setup_file_forever", Title = "Delete a setup's file for good", Destructive = true, OpenWorld = false)]
    [Description("Removes one file of a setup that is in the bin for good, with the app's copy of it. Nothing brings it back. It is refused while the file is not in the bin (delete_setup_file moves it there), and while the queue of a machine still holds a job with it, a finished one included. The setup, its other files and the file it was made from elsewhere on the computer are not touched." + UserStepAttribute.Note)]
    public Task<CallToolResult> DeleteSetupFileForever(
        [Description("The setup's file, by its id (get_setup names the deleted ones too).")] long file,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var gone = library.GetDeletedFile(file);
        RequireNotQueued(gone.OriginalFileName, _queues.ToFile(file));
        var step = McpTexts.Of("Did.DeleteSetupFileForever", gone.OriginalFileName);
        await workspace.ConfirmAsync(step, stop, forGood: true,
            wording: [McpTexts.Of("Ask.DeleteSetupFileForever", gone.OriginalFileName, library.Get(gone.SetupId).Name)]);
        RequireNotQueued(gone.OriginalFileName, _queues.ToFile(file)); // the answer can take two minutes
        library.DeleteFileForever(file);
        workspace.Did(step, setup: gone.SetupId);
        return new { deleted_for_good = gone.OriginalFileName, setup = gone.SetupId };
    });

    // ---------- shared ----------

    /// <summary>The options with the changes in them, when they are ones a setup can keep.</summary>
    private static JobStartOptions Changed(JobStartOptions options, JobOptionChanges? changes)
    {
        if (changes is null) return options;
        var before = options.Clone();
        changes.ApplyTo(options);
        // Nobody types these into a field that would say what is wrong: a number outside its limits is refused. A
        // setup has a place for the job options the app knows only; any other would be dropped without a word.
        JobOptionLimits.Require(options, before, numbers: true);
        return options;
    }

    private static LocalizedException NothingToChange() => new(McpTexts.Of("Setup.NothingToChange"));

    private List<(string Machine, long? Setup)> Loaded() =>
        sessions.Connected.Select(s => (s.Address, controls.Get(s).Setup?.Id)).ToList();

    private static List<string> OnMachines(IEnumerable<(string Machine, long? Setup)> loaded, Setup setup) =>
        loaded.Where(l => l.Setup == setup.Id).Select(l => l.Machine).ToList();

    private static string Named(List<string> files) =>
        string.Join(", ", files.Take(NamedFiles)) + (files.Count > NamedFiles ? ", …" : "");

    /// <summary>Refuses what the database would refuse, in words and before the user is asked or a file's entry is gone.</summary>
    private void RequireNotQueued(string what, IReadOnlyList<string> machines)
    {
        if (machines.Count == 0) return;
        throw new LocalizedException(McpTexts.Of("Setup.StillQueued", what, string.Join(", ", machines.Select(m => directory.Find(m)?.Name ?? m))));
    }
}
