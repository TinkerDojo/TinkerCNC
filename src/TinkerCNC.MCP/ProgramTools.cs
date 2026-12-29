using System.Text;
using TinkerCNC.Host.Localization;
using TinkerCNC.Transfer;

namespace TinkerCNC.MCP;

/// <summary>
/// The program on the job card: choosing one, wherever it comes from, and reading it. Nothing here starts it: a
/// program reaches the machine's motion only with start_job, which is the user's step.
/// </summary>
[McpServerToolType]
public sealed class ProgramTools(Workspace workspace, JobControls controls, JobTrackers trackers, SetupLibrary library, GivenFiles files)
{
    /// <summary>The most lines one answer holds.</summary>
    private const int MaxLines = 500;

    [McpServerTool(Name = "get_program_lines", Title = "Read lines of the program", ReadOnly = true, OpenWorld = false)]
    [Description("Reads a range of lines of the G-code program: of the one the machine runs, or, when none runs, of the one chosen to start next. Each line of the answer begins with its number and a bar (\"12| G1 X10\"). Where a job begins at a later operation or resumes, these are the lines of the copy that will run. Sends nothing to the machine.")]
    public Task<CallToolResult> GetProgramLines(
        [Description("The machine, by address or name.")] string machine,
        [Description("The first line to read; lines count from 1.")] int from = 1,
        [Description("How many lines to read, 1 to 500.")] int count = 100) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Program"), session.Address);
        var (control, tracker) = (controls.Get(session), trackers.Get(session));
        var chosen = tracker.IsPlaying ? null : control.Program;
        var analysis = chosen?.Analysis ?? tracker.Timeline?.Analysis ?? throw new LocalizedException(HostTexts.Of("Program.ChooseFirst"));
        if (from < 1 || from > analysis.LineCount)
            throw new LocalizedException(Text.Plain($"The program has the lines 1 to {analysis.LineCount}; there is no line {from}."));
        if (count is < 1 or > MaxLines) throw new LocalizedException(Text.Plain($"Read 1 to {MaxLines} lines at a time."));
        var lines = analysis.Lines.Skip(from - 1).Take(count).ToList();
        return new
        {
            program = chosen?.Source.FileName ?? tracker.File?.FileName,
            running = tracker.IsPlaying,
            running_line = tracker.CurrentLine,
            line_count = analysis.LineCount,
            from,
            to = from + lines.Count - 1,
            lines = lines.Select((line, index) => $"{from + index}| {line}").ToList(),
        };
    });

    [McpServerTool(Name = "list_machine_files", Title = "List the programs on the machine", ReadOnly = true, OpenWorld = false)]
    [Description("Asks the machine for the programs on its own storage (the folder /sd/gcodes), newest first, each with its path, size and date. load_machine_program loads one of them. Refused while a job runs, as the machine takes no hold and no stop during a transfer. Moves nothing.")]
    public Task<CallToolResult> ListMachineFiles(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        workspace.Looking(McpTexts.Of("Looking.MachineFiles"), session.Address);
        var control = controls.Get(session);
        await control.RefreshFilesAsync();
        return new
        {
            machine = session.Address,
            folder = RemotePath.GCodeDirectory,
            files = (control.MachineFiles ?? []).Select(f => new
            {
                path = RemotePath.Combine(RemotePath.GCodeDirectory, f.Name),
                name = f.Name,
                bytes = f.Size,
                modified_on_machine = f.Modified, // the machine's own clock, in its own time
            }).ToList(),
        };
    });

    [OwnStep("Puts the program on the job card; it is only read here, and nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "load_program_file", Title = "Load a program from this computer", Destructive = false, OpenWorld = false)]
    [Description("Loads a G-code file from the computer TinkerCNC runs on as the program to start next, in place of the one chosen before. It gets the machine's own start options, not a setup's (load_setup_file does that); the auto Z probe, where it is on, goes to the middle of the program. The file is taken byte for byte, up to 100 MB. Nothing is sent to the machine and nothing starts: start_job does that.")]
    public Task<CallToolResult> LoadProgramFile(
        [Description("The machine, by address or name.")] string machine,
        [Description("The full path of the G-code file on the computer TinkerCNC runs on.")] string path,
        [Description("What the program is called, and the name it gets on the machine. Leave out for the file's own name.")] string? name = null) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var file = files.Read(path, name);
        return await LoadAsync(session, file.Name, control => control.LoadLocalAsync(file.Name, file.Content));
    });

    [OwnStep("Puts the program on the job card; it is only read here, and nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "load_program_text", Title = "Load a program given as text", Destructive = false, OpenWorld = false)]
    [Description("Loads G-code given as text as the program to start next, in place of the one chosen before, as load_program_file does with a file. Nothing is sent to the machine and nothing starts: start_job does that. To keep the program, save it to a setup (save_job_to_setup, save_job_as_setup).")]
    public Task<CallToolResult> LoadProgramText(
        [Description("The machine, by address or name.")] string machine,
        [Description("What the program is called, with its ending (\"face.nc\"); also its name on the machine.")] string name,
        [Description("The G-code, line by line.")] string content) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        if (string.IsNullOrWhiteSpace(content)) throw new LocalizedException(Text.Plain("The program is empty. Give its G-code as content."));
        var called = ProgramFile.NameOf(name);
        var bytes = Encoding.UTF8.GetBytes(content);
        ProgramFile.RequireFits(called, bytes.Length);
        return await LoadAsync(session, called, control => control.LoadLocalAsync(called, bytes));
    });

    [OwnStep("The machine only sends a copy of the file; nothing moves, and nothing starts before a start.")]
    [McpServerTool(Name = "load_machine_program", Title = "Load a program from the machine", Destructive = false, OpenWorld = false)]
    [Description("Loads a program that is on the machine's own storage as the one to start next: it is downloaded to be read and analysed (or taken from the copies kept here when it is unchanged). It gets the machine's own start options, as load_program_file does. Refused while a job runs, as the machine takes no hold and no stop during a transfer. Nothing starts: start_job does that.")]
    public Task<CallToolResult> LoadMachineProgram(
        [Description("The machine, by address or name.")] string machine,
        [Description("The path of the program on the machine, as list_machine_files gives it (/sd/gcodes/part.nc).")] string path) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        return await LoadAsync(session, RemotePath.FileName(path), async control =>
        {
            if (control.IsBusy) throw new LocalizedException(HostTexts.Of("Job.Busy"));
            await control.LoadFromMachineAsync(path);
            if (control.LastError is { } error) throw new LocalizedException(error);
        });
    });

    [OwnStep("Puts the setup's file with its options on the job card; nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "load_setup_file", Title = "Load a setup's file", Destructive = false, OpenWorld = false)]
    [Description("Loads one of a setup's files as the program to start next. A file of another setup than the loaded one comes with that setup's start options exactly as saved; another file of the loaded setup (the next piece) keeps the options as they are set now. When start options were changed and not saved to the loaded setup, a file of another setup would replace them: an AI is refused then, unless it says discard_changes. Nothing is sent to the machine and nothing starts: start_job does that.")]
    public Task<CallToolResult> LoadSetupFile(
        [Description("The machine, by address or name.")] string machine,
        [Description("The id of the setup's file (get_setup lists a setup's files).")] long file,
        [Description("Let start options go that were changed and not saved to their setup. Ask the user first: the changes may be theirs.")] bool discard_changes = false) =>
        workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        var chosen = library.GetFile(file);
        return await LoadAsync(session, chosen.OriginalFileName, control =>
        {
            // The dashboard asks the user about it before it calls.
            if (workspace.Actor.Ai && !discard_changes && control.LosesChanges(chosen))
                throw new LocalizedException(McpTexts.Of("Job.UnsavedOptions", control.Setup?.Name, chosen.OriginalFileName));
            return control.LoadSetupFileAsync(file);
        });
    });

    [OwnStep("Puts the last program on the job card again; nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "load_last_run", Title = "Load the last job again", Destructive = false, OpenWorld = false)]
    [Description("Loads the program of the job that ended last on this machine again, with the start options as they are, to run it once more: whole, or from one of its tool operations when it ended early (get_job says in which operation, as last_job.interrupted_operation). From a later operation probing is off and the work origin is kept, as the piece has not moved. Nothing starts: start_job does that.")]
    public Task<CallToolResult> LoadLastRun(
        [Description("The machine, by address or name.")] string machine,
        [Description("The index of the tool operation to begin at, as get_job gives it. Leave out for the whole file.")] int? operation = null) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        RequireOperation(operation);
        return await LoadAsync(session, trackers.Get(session).LastRun?.FileName ?? "", control => control.LoadLastRunAsync(operation));
    });

    [OwnStep("Chooses where the program will begin and makes the shortened copy here; nothing is sent to the machine before a start.")]
    [McpServerTool(Name = "set_start_operation", Title = "Choose where the job begins", Destructive = false, OpenWorld = false)]
    [Description("Chooses the tool operation the loaded program will begin at, for a piece that was cut in part: a copy without what comes before is made. The scan of the outline, the Z probe and leveling are switched off for it and the work origin is kept, as the piece has not moved; set_job_options can switch them on again. Operation 0 is the whole file again, with those options as they were; that also undoes load_lost_job. Nothing starts: start_job does that.")]
    public Task<CallToolResult> SetStartOperation(
        [Description("The machine, by address or name.")] string machine,
        [Description("The index of the operation, as get_job lists the program's operations; 0 for the whole file.")] int operation) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        RequireOperation(operation);
        var control = controls.Get(session);
        control.RequirePreparing();
        await control.StartFromAsync(operation);
        workspace.Did(control.StartSegment is { } begins ? McpTexts.Of("Did.JobStartsAt", begins.DisplayLabel) : McpTexts.Of("Did.JobStartsWhole"), session.Address);
        return JobAnswers.Chosen(session, control);
    });

    [OwnStep("Takes the program off the job card; its file stays where it came from, and nothing is sent to the machine.")]
    [McpServerTool(Name = "clear_program", Title = "Forget the loaded program", Destructive = true, OpenWorld = false)]
    [Description("Takes the program that is chosen to start next off the job card, so none is loaded. The file it came from, its setup and what is on the machine stay. A program that was only given as text and not saved to a setup is gone from the card. Refused while a job runs.")]
    public Task<CallToolResult> ClearProgram(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        var control = controls.Get(session);
        control.RequirePreparing();
        var name = control.Program?.Source.FileName ?? throw new LocalizedException(Text.Plain("No program is loaded."));
        control.Clear();
        workspace.Did(McpTexts.Of("Did.ClearProgram", name), session.Address);
        return new { machine = session.Address, cleared = name };
    });

    // The user's: nothing moves with it, but for as long as the machine sends the file it takes no hold and no stop,
    // and that while a job runs.
    [UserStep]
    [McpServerTool(Name = "refetch_program", Title = "Fetch the running program again", Destructive = false, OpenWorld = false)]
    [Description("Asks the machine which file it is running and downloads it again, for when the job card shows no program or the wrong one while a job runs. The app does this by itself when a job begins. The job goes on; but during a download the machine takes no hold and no stop, so do not call it without need. When it cannot be fetched, the answer says why." + UserStepAttribute.Note)]
    public Task<CallToolResult> RefetchProgram(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine);
        if (controls.Get(session).WhyNotRunning is { } reason) throw new LocalizedException(reason);
        var step = McpTexts.Of("Did.RefetchProgram");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.RefetchProgram")]);
        if (controls.Get(session).WhyNotRunning is { } since) throw new LocalizedException(since);
        var tracker = trackers.Get(session);
        await tracker.RefreshAsync();
        workspace.Did(step, session.Address);
        return new
        {
            machine = session.Address,
            program = tracker.File?.FileName,
            path = tracker.File?.Path,
            fetched = tracker.Phase == JobPhase.Ready,
            problem = tracker.Error?.ToString() ?? (tracker.Phase == JobPhase.NoFileReported ? "The machine did not say which file it is running." : null),
        };
    });

    private async Task<object> LoadAsync(MachineSession session, string name, Func<JobControl, Task> load)
    {
        var control = controls.Get(session);
        await load(control);
        workspace.Did(McpTexts.Of("Did.LoadProgram", name), session.Address);
        return JobAnswers.Chosen(session, control);
    }

    private static void RequireOperation(int? operation)
    {
        if (operation < 0) throw new LocalizedException(HostTexts.Of("Restart.NoSuchOperation"));
    }
}
