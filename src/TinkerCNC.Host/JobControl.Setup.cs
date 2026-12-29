using Microsoft.Data.Sqlite;
using TinkerCNC.Jobs;
using TinkerCNC.Programs;

namespace TinkerCNC.Host;

/// <summary>Setups (<see cref="SetupLibrary"/>): loading one of a setup's files, saving the chosen program and its options.</summary>
public sealed partial class JobControl
{
    /// <summary>The setup whose options the chosen program was loaded with or saved to, as it is stored; null otherwise.</summary>
    public Setup? Setup { get; private set; }

    /// <summary>The setup's file the chosen program is, when it is one; null for any other file.</summary>
    public SetupFile? SetupFile { get; private set; }

    /// <summary>
    /// Whether the options differ from the loaded setup's. What a restart or a resume switched off for its one run
    /// is no change to the setup (<see cref="WholeRunOptions"/>).
    /// </summary>
    public bool SetupChanged => Setup is { } setup && !OptionColumns.Same(setup.Options, WholeRunOptions);

    /// <summary>
    /// Whether choosing that file would replace options that were changed here and not saved: it belongs to another
    /// setup than the loaded one.
    /// </summary>
    public bool LosesChanges(SetupFile file) => SetupChanged && file.SetupId != Setup?.Id;

    /// <summary>
    /// Chooses one of a setup's files. A file of another setup comes with that setup's options exactly as saved;
    /// another file of the loaded setup (the next piece) keeps the options as they are set here, saved or not.
    /// </summary>
    /// <exception cref="SetupException">The file or its setup is deleted, or its copy is gone.</exception>
    public Task LoadSetupFileAsync(long fileId)
    {
        var file = _library.GetFile(fileId);
        if (file.IsDeleted) throw new SetupException(HostTexts.Of("Setup.Deleted", file.OriginalFileName));
        if (_library.Get(file.SetupId) is { IsDeleted: true } deleted) throw new SetupException(HostTexts.Of("Setup.Deleted", deleted.Name));
        return ChooseAsync(file.OriginalFileName, () =>
        {
            var setup = _library.Get(file.SetupId);
            var content = _library.ReadFile(file);
            var analysis = _cache.Add(file.OriginalFileName, content);
            ForgetRestart(); // the next piece is a whole file again, with the options as they were before a restart
            if (setup.Id != Setup?.Id) Options = setup.Options.Clone();
            Use(SourceOf(setup, file.OriginalFileName, content), content, analysis, setup, file);
        });
    }

    /// <summary>
    /// Adds the chosen program to a setup (unless it is that setup's file already); the program is that setup's
    /// afterwards, and its options and the setup's agree: the setup takes the options as they are set here
    /// (<paramref name="storeOptions"/>), or the program takes the setup's. Only the loaded setup is left as it is,
    /// with what was changed here still to be saved or reverted. With a later tool or a resume chosen, it is the
    /// whole file that is saved (<see cref="WholeProgram"/>), with the options of a whole run; the restart stays
    /// chosen for its one run.
    /// </summary>
    public void SaveToSetup(long setupId, bool storeOptions)
    {
        RequireIdle();
        var program = WholeProgram ?? throw new SetupException(HostTexts.Of("Program.ChooseFirst"));
        var setup = storeOptions ? _library.UpdateOptions(setupId, WholeRunOptions) : _library.Get(setupId);
        var file = SetupFile?.SetupId == setupId ? SetupFile : _library.AddFile(setupId, program.Source.FileName, program.Content);
        if (!storeOptions && setupId != Setup?.Id) TakeOptions(setup.Options);
        Adopt(_library.Get(setupId), file, program);
    }

    /// <summary>
    /// Creates a setup with the options as they are now and the chosen program as its first file (the whole file,
    /// as in <see cref="SaveToSetup"/>).
    /// </summary>
    /// <exception cref="SetupNameTakenException">Another setup has that name.</exception>
    public void SaveAsNewSetup(string name, string notes)
    {
        RequireIdle();
        var program = WholeProgram ?? throw new SetupException(HostTexts.Of("Program.ChooseFirst"));
        var setup = _library.Create(name, notes, WholeRunOptions);
        var file = _library.AddFile(setup.Id, program.Source.FileName, program.Content);
        Adopt(setup, file, program);
    }

    /// <summary>Stores the changed options in the loaded setup.</summary>
    public void SaveChanges()
    {
        RequireIdle();
        var setup = Setup ?? throw new SetupException(HostTexts.Of("Setup.NoneLoaded"));
        Setup = _library.UpdateOptions(setup.Id, WholeRunOptions);
        _session.NotifyChanged();
    }

    /// <summary>Puts the options back to the loaded setup's, as they are stored.</summary>
    public void RevertChanges()
    {
        RequireIdle();
        var setup = Setup ?? throw new SetupException(HostTexts.Of("Setup.NoneLoaded"));
        TakeOptions(setup.Options);
        _session.NotifyChanged();
    }

    /// <summary>The whole program is the setup's file from now on; a restart or resume of it stays chosen.</summary>
    private void Adopt(Setup setup, SetupFile file, SelectedProgram whole)
    {
        (Setup, SetupFile) = (setup, file);
        (_optionsSetupId, _optionsFileId) = (setup.Id, file.Id);
        var adopted = whole with { Source = SourceOf(setup, file.OriginalFileName, whole.Content) };
        if (_wholeProgram is null) Program = adopted;
        else _wholeProgram = adopted;
        _session.NotifyChanged();
    }

    /// <summary>
    /// Chooses a file for the queue, with its options exactly as given, and a restart if asked. The Z probe point stays where it was set, also outside the file's cutting area:
    /// whoever set it knows where the stock is, and a point moved here would be probed unseen.
    /// </summary>
    /// <param name="setup">The setup it belongs to, if any (its starts are counted).</param>
    /// <param name="file">The setup's file it is, or null for a copy queued for its runs only.</param>
    /// <param name="options">The options it runs with: the setup's, or the entry's own.</param>
    /// <param name="restartSegment">Index of the tool operation to begin at, after a failure.</param>
    public void LoadQueued(Setup? setup, SetupFile? file, string fileName, byte[] content, JobStartOptions options, int? restartSegment)
    {
        RequireIdle();
        var source = setup is null
            ? new LocalProgram(fileName, content, HostTexts.Of("Program.Queued"))
            : new LocalProgram(fileName, content, HostTexts.Of("Program.FromSetupQueued", setup.Name));
        Use(source, content, _cache.Add(fileName, content), setup, file);
        Options = options.Clone(); // exactly these: no Z probe point moved for a file without a setup
        if (Options.ZProbe && Program!.Bounds is { } bounds && !Options.ZProbeWithin(bounds))
            _session.Note($"Queue: the Z probe point of {fileName} lies outside its cutting area; it is probed there, as set.");
        if (restartSegment is { } index) BeginAt(index);
    }

    private static LocalProgram SourceOf(Setup setup, string fileName, byte[] content) =>
        new(fileName, content, HostTexts.Of("Program.FromSetup", setup.Name));

    /// <summary>Follows changes made in the library (here or in another window) to the loaded setup and file.</summary>
    private void OnLibraryChanged()
    {
        if (Setup is not { } loaded) return;
        var fresh = _library.Find(loaded.Id);
        if (fresh is null || fresh.IsDeleted)
        {
            Setup = null;
            SetupFile = null;
        }
        else
        {
            Setup = fresh;
            FollowFile(fresh);
        }
        _session.NotifyChanged();
    }

    private void FollowFile(Setup setup)
    {
        if (SetupFile is not { } loaded) return;
        var fresh = _library.FindFile(loaded.Id);
        if (fresh is null || fresh.IsDeleted)
            SetupFile = null;
        else if (fresh.StoredFile != loaded.StoredFile && !IsBusy && TryRead(fresh) is { } content)
            Use(SourceOf(setup, fresh.OriginalFileName, content), content, _cache.Add(fresh.OriginalFileName, content), setup, fresh); // new file, same options
        else
            SetupFile = fresh;
    }

    private byte[]? TryRead(SetupFile file)
    {
        try { return _library.ReadFile(file); }
        catch (SetupException) { return null; }
    }

    /// <summary>The job is running whatever happens here: a failure to count it is only noted.</summary>
    private void CountStart(Setup setup, SetupFile? file)
    {
        try { _library.RecordStart(setup.Id, file?.Id); }
        catch (SqliteException ex) { _session.Note($"Could not count the start of \"{setup.Name}\": {ex.Message}"); }
    }

    private void RequireIdle()
    {
        if (IsBusy) throw new SetupException(HostTexts.Of("Job.Busy"));
    }
}
