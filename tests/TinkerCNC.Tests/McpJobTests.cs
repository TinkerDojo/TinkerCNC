using System.Text;
using TinkerCNC.Host;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.MCP;
using TinkerCNC.Motion;
using TinkerCNC.Programs;
using TinkerCNC.Recovery;

namespace TinkerCNC.Tests;

/// <summary>The tools of the job card, as far as they work without a machine: loading, options, setups, a lost job.</summary>
public sealed class McpJobTests : IAsyncDisposable
{
    private const string Machine = "127.0.0.1:2222";

    private readonly McpTestApp _app = McpTestApp.Start();
    private readonly MachineSession _session;

    public McpJobTests() => _session = _app.Get<MachineSessionManager>().GetOrCreate(Machine, "Mill");

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private JobControl Control => _app.Get<JobControls>().Get(_session);
    private SetupLibrary Library => _app.Get<SetupLibrary>();

    private Task<System.Text.Json.JsonElement> LoadText(byte[] program, string name = "piece.nc") =>
        _app.Ok("load_program_text", new { machine = Machine, name, content = Encoding.UTF8.GetString(program) });

    private Task<System.Text.Json.JsonElement> Change(object options) => _app.Ok("set_job_options", new { machine = Machine, options });

    // ---------- loading ----------

    [Fact]
    public async Task AFileIsLoadedByteForByteUnderTheNameItIsGiven()
    {
        byte[] program = [.. OfflineJobControl.Piece, (byte)'(', 0xE4, (byte)')', (byte)'\r', (byte)'\n']; // not valid UTF-8
        var path = Path.Combine(_app.Temp.Root, "0a1b2c.gcode");
        await File.WriteAllBytesAsync(path, program);

        var loaded = await _app.Ok("load_program_file", new { machine = Machine, path, name = "piece.nc" });

        Assert.Equal("piece.nc", loaded.Text("program"));
        Assert.Equal(program, Control.Program!.Content);
        Assert.NotNull(loaded.Text("why_not_start")); // it is loaded, and nothing more: the machine is not connected
    }

    [Theory]
    [InlineData("piece.nc", "Give its whole path")]
    [InlineData("/there/is/no/piece.nc", "There is no file")]
    public async Task AFileThatCannotBeReadIsRefusedInWords(string path, string reason) =>
        Assert.Contains(reason, await _app.Refused("load_program_file", new { machine = Machine, path }));

    [Theory]
    [InlineData("a.nc\nplay b.nc")] // the name goes into commands, where a line break begins one of its own
    [InlineData("..")]
    [InlineData("folder/")]
    public async Task ANameThatIsNoneIsRefused(string name)
    {
        Assert.Contains("no name for a program file", await _app.AiRefused("load_program_text", new { machine = Machine, name, content = "G0 X1" }));
        Assert.Null(Control.Program);
    }

    [Fact]
    public async Task TheJobSaysWhatIsLoadedAndTheLinesCanBeRead()
    {
        await LoadText(OfflineJobControl.TwoTools);

        var job = await _app.AiOk("get_job", new { machine = Machine });
        var lines = await _app.AiOk("get_program_lines", new { machine = Machine, from = 2, count = 2 });

        Assert.Equal([1.0, 2.0], job.Items("program.operations").Select(o => o.Number("tool")!.Value));
        Assert.Equal((10, 110, -1), (job.Number("program.cuts.x.min"), job.Number("program.cuts.x.max"), job.Number("program.cuts.z.min")));
        Assert.False(job.Flag("start.possible"));
        Assert.Null(job.At("running"));
        Assert.Equal(["2| M6 T1", "3| G0 X10 Y20 Z5"], lines.Items("lines").Select(l => l.GetString()));
        Assert.Contains("there is no line 900", await _app.AiRefused("get_program_lines", new { machine = Machine, from = 900 }));
        Assert.Contains("1 to 500", await _app.AiRefused("get_program_lines", new { machine = Machine, count = 501 }));
    }

    [Fact]
    public async Task TheJobBeginsAtAnOperationAndAtTheWholeFileAgain()
    {
        await LoadText(OfflineJobControl.TwoTools);
        await Change(new { leveling = true });

        var later = await _app.AiOk("set_start_operation", new { machine = Machine, operation = 1 });
        Assert.Equal((1, false), (later.Number("begins_at_operation"), later.Flag("options.leveling")));

        var whole = await _app.AiOk("set_start_operation", new { machine = Machine, operation = 0 });
        Assert.Equal((null, true, "piece.nc"), (whole.Number("begins_at_operation"), whole.Flag("options.leveling"), whole.Text("program")));
        Assert.Contains("no such operation", await _app.AiRefused("set_start_operation", new { machine = Machine, operation = -1 }));
    }

    [Fact]
    public async Task AProgramIsForgottenOnce()
    {
        await LoadText(OfflineJobControl.Piece);

        await _app.AiOk("clear_program", new { machine = Machine });

        Assert.Null(Control.Program);
        Assert.Contains("No program is loaded", await _app.AiRefused("clear_program", new { machine = Machine }));
    }

    // ---------- the options ----------

    [Fact]
    public async Task OnlyTheOptionsThatAreNamedChange()
    {
        await LoadText(OfflineJobControl.Piece);
        await Change(new { scan_margin = true, modes = new Dictionary<string, bool> { ["blow"] = true } });

        var changed = await _app.AiOk("set_job_options", new { machine = Machine, options = new { leveling_points_x = 9, modes = new Dictionary<string, bool> { ["extout"] = true } } });

        Assert.Equal((true, 9, 5), (changed.Flag("options.scan_margin"), changed.Number("options.leveling_points_x"), changed.Number("options.leveling_points_y")));
        Assert.True(Control.Options.Modes["blow"] && Control.Options.Modes["extout"]);
    }

    [Fact]
    public async Task TheZProbeGoesToTheMiddleUnlessAPointIsGivenAndKeepsItWhenItsOriginChanges()
    {
        await LoadText(OfflineJobControl.Piece); // X10 Y20 to X110 Y80

        var on = await Change(new { z_probe = true });
        Assert.Equal((50, 30), (on.Number("options.z_probe_offset_x"), on.Number("options.z_probe_offset_y")));

        var from = await Change(new { z_probe_from_work_origin = true });
        Assert.Equal((60, 50), (from.Number("options.z_probe_offset_x"), from.Number("options.z_probe_offset_y")));

        await Change(new { z_probe = false });
        var given = await Change(new { z_probe = true, z_probe_offset_x = 7 });
        Assert.Equal((7, 50), (given.Number("options.z_probe_offset_x"), given.Number("options.z_probe_offset_y")));

        await _app.Ok("center_z_probe", new { machine = Machine });
        Assert.Equal((false, 50, 30), (Control.Options.ZProbeFromWorkOrigin, Control.Options.ZProbeOffsetX, Control.Options.ZProbeOffsetY));
    }

    [Theory]
    [InlineData("leveling_points_x", 16, "2 to 15 points")]
    [InlineData("leveling_points_y", 1, "2 to 15 points")]
    [InlineData("leveling_height", 0.2, "between 0.5 and 50 mm")]
    [InlineData("leveling_height", 51, "between 0.5 and 50 mm")]
    [InlineData("xyz_probe_height", -1, "height of the XYZ probe block")]
    [InlineData("xyz_probe_tool_diameter", -0.1, "diameter of the tool")]
    public async Task AnAiIsRefusedANumberOutsideItsLimitsAndNothingElseChangesEither(string option, double value, string reason)
    {
        var refused = await _app.AiRefused("set_job_options",
            new { machine = Machine, options = new Dictionary<string, object> { ["scan_margin"] = true, [option] = value } });

        Assert.Contains(reason, refused);
        Assert.False(Control.Options.ScanMargin);
    }

    [Fact]
    public async Task WhatTheUserTypesStaysInTheFieldAndTheStartIsRefused()
    {
        await LoadText(OfflineJobControl.Piece);

        await Change(new { leveling = true, leveling_height = 77 });

        Assert.Equal(77, Control.Options.LevelingHeight);
        Assert.Throws<JobStartException>(() => Control.Plan());
        await _app.AiOk("set_job_options", new { machine = Machine, options = new { scan_margin = true } }); // it is not the AI's number
    }

    [Fact]
    public async Task WhatIsNoNumberOrNoOptionIsRefusedForEverybody()
    {
        Assert.Contains("must be a number", await _app.Refused("set_job_options", new { machine = Machine, options = new { origin_offset_x = "NaN" } }));
        Assert.Contains("no job option \"rm\"", await _app.Refused("set_job_options",
            new { machine = Machine, options = new { modes = new Dictionary<string, bool> { ["rm"] = true } } }));
        Assert.Contains("at least one option", await _app.Refused("set_job_options", new { machine = Machine, options = new { } }));
    }

    // ---------- setups ----------

    [Fact]
    public async Task TheJobIsSavedAsASetupChangedSavedAndPutBack()
    {
        await LoadText(OfflineJobControl.Piece);

        var saved = await _app.AiOk("save_job_as_setup", new { machine = Machine, name = "Coasters", notes = "Walnut" });
        var changed = await Change(new { scan_margin = true });
        Assert.True(changed.Flag("options_differ_from_setup"));

        var back = await _app.AiOk("revert_job_changes", new { machine = Machine });
        Assert.Equal((false, false), (back.Flag("options_differ_from_setup"), back.Flag("options.scan_margin")));

        await Change(new { scan_margin = true });
        await _app.AiOk("save_job_changes", new { machine = Machine });
        Assert.True(Library.Get((long)saved.Number("setup")!)!.Options.ScanMargin);
        Assert.Contains("already exists", await _app.AiRefused("save_job_as_setup", new { machine = Machine, name = "Coasters" }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASetupTakesTheOptionsOrGivesItsOwn(bool store)
    {
        var signs = Library.Create("Signs", "", new JobStartOptions { Leveling = true });
        await LoadText(OfflineJobControl.Piece);

        await _app.AiOk("save_job_to_setup", new { machine = Machine, setup = signs.Id, store_options = store });

        Assert.Equal(!store, Control.Options.Leveling);
        Assert.Equal(!store, Library.Get(signs.Id)!.Options.Leveling);
        Assert.Single(Library.FilesOf(signs.Id, includeDeleted: false));
    }

    [Fact]
    public async Task AnAiDoesNotReplaceUnsavedOptionsUnasked()
    {
        var (first, other) = (Library.Create("Coasters", "", new JobStartOptions()), Library.Create("Signs", "", new JobStartOptions()));
        var (a, b) = (Library.AddFile(first.Id, "a.nc", OfflineJobControl.Piece), Library.AddFile(other.Id, "b.nc", OfflineJobControl.Piece));
        await _app.AiOk("load_setup_file", new { machine = Machine, file = a.Id });
        await Change(new { scan_margin = true });

        Assert.Contains("not saved to the setup \"Coasters\"", await _app.AiRefused("load_setup_file", new { machine = Machine, file = b.Id }));
        Assert.Equal(a.Id, Control.SetupFile!.Id);

        await _app.AiOk("load_setup_file", new { machine = Machine, file = b.Id, discard_changes = true });
        Assert.Equal(b.Id, Control.SetupFile!.Id);
    }

    [Fact]
    public async Task ADeletedSetupsFileIsNotLoaded()
    {
        var setup = Library.Create("Coasters", "", new JobStartOptions());
        var file = Library.AddFile(setup.Id, "a.nc", OfflineJobControl.Piece);
        Library.Delete(setup.Id);

        Assert.Contains("was deleted", await _app.Refused("load_setup_file", new { machine = Machine, file = file.Id }));
        Assert.Null(Control.Program);
    }

    // ---------- the run ----------

    [Theory]
    [InlineData("start_job")]
    [InlineData("resume_job")]
    [InlineData("pause_job")]
    [InlineData("stop_job")]
    [InlineData("stop_held_job")]
    [InlineData("list_machine_files")]
    [InlineData("refetch_program")]
    public async Task WhatNeedsTheMachineSaysThatItIsNotConnected(string tool)
    {
        await LoadText(OfflineJobControl.Piece);
        Assert.Contains("not connected", await _app.Refused(tool, new { machine = Machine }));
    }

    [Fact]
    public async Task TheQuestionSaysWhatTheStartDoes()
    {
        await LoadText(OfflineJobControl.TwoTools);
        await Change(new { work_origin = "bed_corner", origin_offset_x = 12.5, z_probe = true, z_probe_offset_x = -20, z_probe_offset_y = 0 });

        var question = Question(waiting: 2);

        Assert.Contains("starts at once, without the wait for the go", question[0]);
        Assert.Contains(question, line => line.StartsWith("Work origin: bed corner + (12.5, 0)", StringComparison.Ordinal));
        Assert.Contains(question, line => line.StartsWith("Before the program: ", StringComparison.Ordinal) && line.Contains("Z probe", StringComparison.Ordinal));
        Assert.Contains(question, line => line.Contains("X-10 Y20", StringComparison.Ordinal) && line.Contains("outside the program's area", StringComparison.Ordinal));
        Assert.Contains(question, line => line.StartsWith("Tools it asks for: T1", StringComparison.Ordinal) && line.Contains("T2", StringComparison.Ordinal));
        Assert.Contains(question, line => line.Contains("down to Z-1", StringComparison.Ordinal));
        Assert.StartsWith("2 entries of the queue follow", question[^1]);
    }

    [Fact]
    public async Task TheQuestionSaysWhatIsLeftAsItIs()
    {
        await LoadText(OfflineJobControl.TwoTools);
        await Change(new { leveling = true });
        await _app.Ok("set_start_operation", new { machine = Machine, operation = 1 });

        var question = Question(waiting: 0);

        Assert.Contains(question, line => line.StartsWith("It begins at T2", StringComparison.Ordinal));
        Assert.Contains(question, line => line.Contains("without a height map", StringComparison.Ordinal));
        Assert.Contains("Work origin: unchanged", question);
        Assert.Contains(question, line => line.StartsWith("Z zero is not measured", StringComparison.Ordinal));
    }

    // As JobControl.Plan() makes it; that one asks the machine for its travel first.
    private List<string> Question(int waiting)
    {
        var program = Control.Program!;
        MachineTravel travel = new(
        new AxisRange(-207, 0), new AxisRange(-206, 0), new AxisRange(-102, 0), -190.3, -194.114, -3);
        var context = new JobStartContext(travel, program.Bounds, null, null, [], program.SelectsTool, program.WorkOffset);
        var plan = JobStartPlan.Create(Control.Options, context, program.Source.MachinePath);
        return [.. StartQuestion.Lines(Control, _app.Get<JobTrackers>().Get(_session), plan, waiting).Select(line => line.ToString())];
    }

    // ---------- a job that was cut off ----------

    [Fact]
    public async Task WithoutALostJobThereIsNothingToResumeOrForget()
    {
        Assert.Contains("no stopped job", await _app.Refused("load_lost_job", new { machine = Machine }));
        Assert.Contains("no stopped job", await _app.Refused("discard_lost_job", new { machine = Machine }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheUserLetsAnAiForgetALostJob(bool? answer)
    {
        _app.Get<JobSnapshotRepository>().Save(new JobSnapshot(Machine, "piece.nc", "0", 4, 8, null, false, DateTime.UtcNow));
        if (answer is not null) _app.OpenDashboard(answer);
        var job = await _app.AiOk("get_job", new { machine = Machine });
        Assert.Equal((4, false), (job.Number("lost_job.line"), job.Flag("lost_job.program_is_kept")));
        Assert.Contains("no longer", await _app.AiRefused("load_lost_job", new { machine = Machine }));

        var forgotten = await _app.Call("discard_lost_job", new { machine = Machine }, McpTestApp.Ai);

        Assert.Equal(answer == true, forgotten.Result.IsError != true);
        Assert.Equal(answer == true, _app.Get<JobRecoveries>().Get(_session).Snapshot is null);
    }
}
