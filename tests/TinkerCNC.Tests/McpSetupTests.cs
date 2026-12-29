using System.Text;
using System.Text.Json;
using TinkerCNC.Host;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.MCP;
using TinkerCNC.Programs;
using TinkerCNC.Queue;

namespace TinkerCNC.Tests;

/// <summary>The tools for setups. They need no machine: every one is tried here, as the user and as an AI.</summary>
public sealed class McpSetupTests
{
    private const string Program = "G90\nG21\nM6 T1\nM3 S10000\nG0 X0 Y0 Z5\nG1 Z-1 F300\nG1 X20 F600\nG1 Y10\nG0 Z5\nM6 T2\nG1 X5 Y5 Z-2 F300\nM30\n";

    private static string FileOnDisk(McpTestApp app, string name, byte[] content)
    {
        var path = Path.Combine(app.Temp.Root, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string FileOnDisk(McpTestApp app, string name = "bracket.nc", string content = Program) =>
        FileOnDisk(app, name, Encoding.UTF8.GetBytes(content));

    private static async Task<long> Create(McpTestApp app, string name = "Bracket", object? options = null) =>
        (await app.AiOk("create_setup", new { name, options })).GetProperty("setup").GetInt64();

    private static async Task<long> AddFile(McpTestApp app, long setup, string name = "bracket.nc") =>
        (await app.AiOk("add_setup_file", new { setup, path = FileOnDisk(app), name })).GetProperty("file").GetInt64();

    private static List<string> Names(JsonElement list) => list.GetProperty("setups").EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToList();

    [Fact]
    public async Task ASetupIsCreatedWithTheDefaultsAndWhatIsNamed()
    {
        await using var app = McpTestApp.Start();

        var plain = await app.AiOk("create_setup", new { name = " Coaster " });
        var set = await app.AiOk("create_setup", new { name = "Bracket", notes = "oak, 6 mm", options = new { z_probe = true, work_origin = "bed_corner", modes = new { vacuum = true } } });

        var library = app.Get<SetupLibrary>();
        var first = library.Get(plain.GetProperty("setup").GetInt64());
        Assert.Equal(("Coaster", ""), (first.Name, first.Notes));
        Assert.True(OptionColumns.Same(new JobStartOptions(), first.Options));
        var second = library.Get(set.GetProperty("setup").GetInt64());
        Assert.Equal("oak, 6 mm", second.Notes);
        Assert.True(second.Options.ZProbe && second.Options.IsOn(JobModes.Vacuum));
        Assert.Equal((WorkOriginChoice.BedCorner, 5), (second.Options.WorkOrigin, second.Options.LevelingPointsX));
    }

    [Fact]
    public async Task ATakenNameIsRefusedAndTheDashboardCanTellThatFromAnyOtherError()
    {
        await using var app = McpTestApp.Start();
        await Create(app);
        var other = await Create(app, "Coaster");

        Assert.Contains("already exists", await app.AiRefused("create_setup", new { name = "bracket" }));
        Assert.IsType<SetupNameTakenException>((await app.Call("create_setup", new { name = "bracket" })).Error);
        Assert.IsType<SetupNameTakenException>((await app.Call("edit_setup", new { setup = other, name = "BRACKET" })).Error);
        Assert.Contains("Give the setup a name", await app.AiRefused("create_setup", new { name = "  " }));
        Assert.Contains("120", await app.AiRefused("create_setup", new { name = new string('x', 121) }));
        Assert.Equal(2, app.Get<SetupLibrary>().List(includeDeleted: true).Count);
    }

    [Fact]
    public async Task EditingChangesOnlyWhatIsNamed()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);

        await app.AiOk("edit_setup", new { setup, notes = "two passes" });
        await app.AiOk("edit_setup", new { setup, name = "Wall bracket" });

        var after = app.Get<SetupLibrary>().Get(setup);
        Assert.Equal(("Wall bracket", "two passes"), (after.Name, after.Notes));
        await app.Ok("edit_setup", new { setup, notes = "" });
        Assert.Equal("", app.Get<SetupLibrary>().Get(setup).Notes);
        Assert.Contains("Nothing was named", await app.AiRefused("edit_setup", new { setup }));
        Assert.Contains("no longer exists", await app.AiRefused("edit_setup", new { setup = 999, name = "x" }));
    }

    [Fact]
    public async Task OptionsAreChangedOneByOneAndWhatWasReadCanBeGivenBack()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app, options: new { leveling = true, leveling_points_x = 7, modes = new { blow = true } });

        await app.AiOk("set_setup_options", new { setup, options = new { timelapse = true, modes = new { vacuum = true } } });

        var options = app.Get<SetupLibrary>().Get(setup).Options;
        Assert.True(options.Leveling && options.Timelapse && options.IsOn(JobModes.Blow) && options.IsOn(JobModes.Vacuum));
        Assert.Equal(7, options.LevelingPointsX);

        var read = (await app.AiOk("get_setup", new { setup })).GetProperty("options");
        var copy = await Create(app, "Copy", read);
        Assert.True(OptionColumns.Same(options, app.Get<SetupLibrary>().Get(copy).Options));
        Assert.Contains("Nothing was named", await app.AiRefused("set_setup_options", new { setup, options = new { } }));
    }

    [Theory]
    [InlineData("""{"leveling_points_x": 1}""", "2 to 15")]
    [InlineData("""{"leveling_points_y": 16}""", "2 to 15")]
    [InlineData("""{"leveling_height": 0.4}""", "0.5")]
    [InlineData("""{"leveling_height": 51}""", "50")]
    [InlineData("""{"xyz_probe_height": -1}""", "probe block")]
    [InlineData("""{"xyz_probe_tool_diameter": -0.1}""", "diameter")]
    [InlineData("""{"origin_offset_x": "NaN"}""", "number")]
    [InlineData("""{"z_probe_offset_y": "Infinity"}""", "number")]
    [InlineData("""{"work_origin": 99}""", "work origin")]
    [InlineData("""{"modes": {"vacum": true}}""", "vacuum, extout")]
    public async Task AnOptionOutsideItsLimitsIsRefusedAndNothingIsStored(string options, string reason)
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        var given = JsonDocument.Parse(options).RootElement;

        Assert.Contains(reason, await app.AiRefused("set_setup_options", new { setup, options = given }));
        Assert.Contains(reason, await app.AiRefused("create_setup", new { name = "Other", options = given }));

        Assert.True(OptionColumns.Same(new JobStartOptions(), app.Get<SetupLibrary>().Get(setup).Options));
        Assert.Single(app.Get<SetupLibrary>().List(includeDeleted: true));
    }

    [Fact]
    public void TheDefaultsAndTheLimitsThemselvesAreFine()
    {
        Assert.Null(Problem(new JobStartOptions()));
        Assert.Null(Problem(new JobStartOptions { LevelingPointsX = 2, LevelingPointsY = 15, LevelingHeight = 0.5, XyzProbeHeight = 0, OriginOffsetX = -40 }));
        Assert.Null(Problem(new JobStartOptions { LevelingHeight = 50 }));
    }

    // A number that was outside its limits before and did not change is not looked at: only what the caller hands over.
    [Fact]
    public void ANumberThatDidNotChangeIsNotLookedAt()
    {
        var typed = new JobStartOptions { LevelingHeight = 9999 };
        var changed = typed.Clone();
        changed.Leveling = true;

        JobOptionLimits.Require(changed, typed, numbers: true);
        JobOptionLimits.Require(new JobStartOptions { LevelingHeight = 9999 }, new JobStartOptions(), numbers: false); // what a field hands over
        Assert.NotNull(Problem(new JobStartOptions { LevelingHeight = 9999 }));
    }

    /// <summary>What is said about options that are handed over new, against the defaults; null when they are fine.</summary>
    private static string? Problem(JobStartOptions options) =>
        Record.Exception(() => JobOptionLimits.Require(options, new JobStartOptions(), numbers: true))?.Message;

    // The limits are named twice, here and where a start is planned: they have to stay the same.
    [Theory]
    [InlineData(0.49, 5)]
    [InlineData(0.5, 5)]
    [InlineData(50, 5)]
    [InlineData(50.1, 5)]
    [InlineData(5, 1)]
    [InlineData(5, 16)]
    public void WhatTheOptionsRefuseTheStartRefusesToo(double height, int points)
    {
        var options = new JobStartOptions { Leveling = true, LevelingHeight = height, LevelingPointsX = points };
        var context = new JobStartContext(new Motion.MachineTravel(new(-200, 0), new(-200, 0), new(-100, 0), null, null, -3), new GCode.ToolpathBounds(0, 0, -1, 10, 10, 5), null, null, []);

        var refused = Record.Exception(() => JobStartPlan.Create(options, context, "/sd/gcodes/a.nc")) as JobStartException;

        Assert.Equal(refused?.Message, Problem(options));
    }

    [Fact]
    public async Task AFileIsKeptByteForByteAndReadWithWhatItsProgramIs()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        byte[] odd = [.. Encoding.UTF8.GetBytes("(caf"), 0xE9, .. Encoding.UTF8.GetBytes(")\r\n" + Program)]; // not valid UTF-8

        var added = await app.AiOk("add_setup_file", new { setup, path = FileOnDisk(app, "odd.nc", odd) });
        var file = added.GetProperty("file").GetInt64();

        var library = app.Get<SetupLibrary>();
        Assert.Equal(odd, library.ReadFile(library.GetFile(file)));
        Assert.Equal("odd.nc", library.GetFile(file).OriginalFileName);
        var read = await app.AiOk("get_setup_file", new { file });
        Assert.Equal(odd.Length, read.GetProperty("facts").GetProperty("size_bytes").GetInt64());
        var program = read.GetProperty("program");
        Assert.Equal([1, 2], program.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("number").GetInt32()));
        Assert.Equal(20, program.GetProperty("cutting_area").GetProperty("x").GetProperty("max").GetDouble());
        Assert.Equal(4, program.GetProperty("operations").EnumerateArray().Single(o => o.GetProperty("name").GetString() == "T1").GetProperty("first_line").GetInt32());
        Assert.True(program.GetProperty("estimated_seconds").GetDouble() > 0);
        Assert.False(read.TryGetProperty("lines", out _));
    }

    [Fact]
    public async Task LinesOfAFileAreReadInPartsOfALimitedLength()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        var path = FileOnDisk(app, "long.nc", string.Join('\n', Enumerable.Range(1, 1200).Select(i => $"G1 X{i} F600")));
        var file = (await app.AiOk("add_setup_file", new { setup, path })).GetProperty("file").GetInt64();

        async Task<JsonElement> Lines(int? first, int? last) => (await app.AiOk("get_setup_file", new { file, first_line = first, last_line = last })).GetProperty("lines");

        var some = await Lines(10, 12);
        Assert.Equal(["G1 X10 F600", "G1 X11 F600", "G1 X12 F600"], some.GetProperty("text").EnumerateArray().Select(l => l.GetString()));
        Assert.False(some.TryGetProperty("cut_short", out _));
        var many = await Lines(601, null);
        Assert.Equal((1100, 500), (many.GetProperty("last_line").GetInt32(), many.GetProperty("text").GetArrayLength()));
        Assert.True(many.GetProperty("cut_short").GetBoolean());
        Assert.Equal(1200, (await Lines(1190, int.MaxValue)).GetProperty("last_line").GetInt32());
        Assert.Contains("1200", (await app.AiRefused("get_setup_file", new { file, first_line = 1201 })).Replace(",", ""));
        await app.AiRefused("get_setup_file", new { file, first_line = 0 });
        await app.AiRefused("get_setup_file", new { file, first_line = int.MaxValue });
        await app.AiRefused("get_setup_file", new { file, first_line = 9, last_line = 8 });
    }

    [Fact]
    public async Task AFileThatCannotBeTakenIsRefusedInWords()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        var good = FileOnDisk(app);
        var large = Path.Combine(app.Temp.Root, "large.nc");
        await using (var sparse = File.Create(large)) sparse.SetLength(ProgramFile.MaxBytes + 1);

        Assert.Contains("There is no file", await app.AiRefused("add_setup_file", new { setup, path = Path.Combine(app.Temp.Root, "none.nc") }));
        Assert.Contains("There is no file", await app.AiRefused("add_setup_file", new { setup, path = "bracket.nc" }));
        Assert.Contains("There is no file", await app.AiRefused("add_setup_file", new { setup, path = app.Temp.Root }));
        Assert.Contains("100 MB", await app.AiRefused("add_setup_file", new { setup, path = large }));
        // Only program files are read, by the name the file has where it lies: nobody reads a key through a setup.
        var key = FileOnDisk(app, "id_ed25519", "secret");
        Assert.Contains("not a program file", await app.AiRefused("add_setup_file", new { setup, path = key }));
        Assert.Contains("not a program file", await app.AiRefused("add_setup_file", new { setup, path = key, name = "key.nc" }));
        Assert.Contains("not a program file", await app.Refused("add_setup_file", new { setup, path = key }));
        Assert.Contains("name", await app.AiRefused("add_setup_file", new { setup, path = good, name = "a.nc\nG0 X0" }));
        Assert.Contains("name", await app.AiRefused("add_setup_file", new { setup, path = good, name = "folder/" }));
        await app.AiRefused("add_setup_file", new { setup = 999, path = good });

        Assert.Empty(app.Get<SetupLibrary>().FilesOf(setup, includeDeleted: true));
        Assert.Empty(Directory.GetFiles(app.Get<SetupLibrary>().Directory));
    }

    [Fact]
    public async Task AReplacedFileKeepsItsIdAndOnlyTheNewVersion()
    {
        await using var app = McpTestApp.Start();
        var file = await AddFile(app, await Create(app));
        var path = FileOnDisk(app, "v2.nc", "G0 X1\n");

        // The version it replaces is kept nowhere: an AI needs the user's click for it.
        Assert.Contains("needs the user's click", await app.AiRefused("replace_setup_file", new { file, path }));
        app.OpenDashboard(answer: true);
        var answer = await app.AiOk("replace_setup_file", new { file, path });

        var library = app.Get<SetupLibrary>();
        Assert.Equal(("v2.nc", "bracket.nc"), (answer.GetProperty("name").GetString(), answer.GetProperty("replaced").GetString()));
        Assert.Equal("G0 X1\n", Encoding.UTF8.GetString(library.ReadFile(library.GetFile(file))));
        Assert.Single(Directory.GetFiles(library.Directory));
    }

    [Fact]
    public async Task ASetupGoesToTheBinAndComesBackUnderAFreeName()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        await AddFile(app, setup);

        await app.AiOk("delete_setup", new { setup });
        var second = await Create(app);

        Assert.Equal(["Bracket"], Names(await app.AiOk("list_setups")));
        Assert.Equal(2, (await app.AiOk("list_setups", new { include_deleted = true })).GetProperty("total").GetInt32());
        Assert.Contains("restore it first", await app.AiRefused("edit_setup", new { setup, notes = "x" }));
        Assert.Contains("restore it first", await app.AiRefused("set_setup_options", new { setup, options = new { timelapse = true } }));
        Assert.Contains("restore it first", await app.AiRefused("delete_setup", new { setup }));
        Assert.IsType<SetupNameTakenException>((await app.Call("restore_setup", new { setup })).Error);

        await app.AiOk("restore_setup", new { setup, name = "Bracket 2" });
        Assert.Equal(["Bracket", "Bracket 2"], Names(await app.AiOk("list_setups")).Order());
        Assert.Single(app.Get<SetupLibrary>().FilesOf(setup, includeDeleted: false));
        Assert.NotEqual(second, setup);
    }

    [Fact]
    public async Task AFileGoesToTheBinAndComesBackOnItsOwn()
    {
        await using var app = McpTestApp.Start();
        var setup = await Create(app);
        var file = await AddFile(app, setup);

        await app.AiOk("delete_setup_file", new { file });

        Assert.Empty((await app.AiOk("list_setups")).GetProperty("setups")[0].GetProperty("files").EnumerateArray());
        Assert.True((await app.AiOk("get_setup", new { setup })).GetProperty("files")[0].TryGetProperty("deleted", out _));
        Assert.Contains("deleted", await app.AiRefused("replace_setup_file", new { file, path = FileOnDisk(app) })); // before anybody is asked
        await app.AiOk("restore_setup_file", new { file });
        Assert.False(app.Get<SetupLibrary>().GetFile(file).IsDeleted);
    }

    [Fact]
    public async Task TheListIsFilteredByNameNotesAndFiles()
    {
        await using var app = McpTestApp.Start();
        await AddFile(app, await Create(app, "Coaster"), "ring.nc");
        await app.Ok("create_setup", new { name = "Sign", notes = "walnut" });

        Assert.Equal(["Coaster"], Names(await app.AiOk("list_setups", new { filter = "RING" })));
        Assert.Equal(["Sign"], Names(await app.AiOk("list_setups", new { filter = "walnut" })));
        Assert.Empty(Names(await app.AiOk("list_setups", new { filter = "steel" })));
        var one = await app.AiOk("list_setups", new { limit = 1 });
        Assert.Equal((2, 1), (one.GetProperty("total").GetInt32(), Names(one).Count));
    }

    [Fact]
    public async Task AFileWhoseCopyIsGoneIsSaidToBeMissing()
    {
        await using var app = McpTestApp.Start();
        var file = await AddFile(app, await Create(app));
        var library = app.Get<SetupLibrary>();
        File.Delete(library.PathOf(library.GetFile(file)));

        var read = await app.AiOk("get_setup_file", new { file });

        Assert.True(read.GetProperty("facts").GetProperty("missing").GetBoolean());
        Assert.False(read.TryGetProperty("program", out _));
        Assert.Contains("is missing", await app.AiRefused("get_setup_file", new { file, first_line = 1 }));
    }

    // Each of the two kinds in the bin: the tool that removes it for good, its arguments, and whether it is still there.
    private static async Task<(string Tool, object Arguments, Func<bool> StillThere)> InTheBin(McpTestApp app, bool wholeSetup)
    {
        var setup = await Create(app);
        var file = await AddFile(app, setup);
        var library = app.Get<SetupLibrary>();
        if (wholeSetup)
        {
            await app.AiOk("delete_setup", new { setup });
            return ("delete_setup_forever", new { setup }, () => library.Find(setup) is not null && Directory.GetFiles(library.Directory).Length == 1);
        }
        await app.AiOk("delete_setup_file", new { file });
        return ("delete_setup_file_forever", new { file }, () => library.FindFile(file) is not null && Directory.GetFiles(library.Directory).Length == 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForGoodIsTheUsersStep(bool wholeSetup)
    {
        await using var app = McpTestApp.Start();
        var (tool, arguments, stillThere) = await InTheBin(app, wholeSetup);

        Assert.Contains("no TinkerCNC dashboard is open", await app.AiRefused(tool, arguments));
        Assert.True(stillThere());
        app.OpenDashboard(answer: false);
        Assert.Contains("declined", await app.AiRefused(tool, arguments));
        Assert.True(stillThere());
        app.CloseDashboards();

        await app.Ok(tool, arguments); // the user's own call asks nobody
        Assert.False(stillThere());
        Assert.Empty(Directory.GetFiles(app.Get<SetupLibrary>().Directory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAiDeletesForGoodOnceTheUserAllowsIt(bool wholeSetup)
    {
        await using var app = McpTestApp.Start();
        app.OpenDashboard(answer: true);
        var (tool, arguments, stillThere) = await InTheBin(app, wholeSetup);

        await app.AiOk(tool, arguments);

        Assert.False(stillThere());
    }

    [Fact]
    public async Task TheUserIsNotAskedAboutWhatIsNotInTheBin()
    {
        await using var app = McpTestApp.Start();
        app.OpenDashboard();
        var asked = 0;
        app.Get<Host.Together.Approvals>().Changed += () => asked++;
        var setup = await Create(app);
        var file = await AddFile(app, setup);

        Assert.Contains("Only deleted setups", await app.AiRefused("delete_setup_forever", new { setup }));
        Assert.Contains("Only deleted files", await app.AiRefused("delete_setup_file_forever", new { file }));
        Assert.Contains("no longer exists", await app.AiRefused("delete_setup_forever", new { setup = 999 }));

        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task TheQuestionNamesWhatIsLost()
    {
        await using var app = McpTestApp.Start();
        app.OpenDashboard();
        var setup = await Create(app);
        await AddFile(app, setup);
        await AddFile(app, setup, "lid.nc");
        await app.AiOk("delete_setup", new { setup });

        var approvals = app.Get<Host.Together.Approvals>();
        Host.Together.Approval? question = null;
        approvals.Changed += () =>
        {
            if (approvals.Open.FirstOrDefault() is not { } open) return;
            question = open;
            approvals.Answer(open.Id, false);
        };
        await app.AiRefused("delete_setup_forever", new { setup });

        Assert.True(question!.ForGood);
        Assert.Equal("Delete setup forever: Bracket", question.What.ToString());
        var said = string.Join("\n", question.Wording!.Select(w => w.ToString()));
        Assert.Contains("2 files go with it: bracket.nc, lid.nc", said);
    }

    // An entry can name the setup's file, or only the setup (a copy queued with its options), and it stays when it is done.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task WhatAQueueStillNamesIsNotDeletedForGoodAndTheUserIsNotAsked(bool byFile, bool done)
    {
        await using var app = McpTestApp.Start();
        app.OpenDashboard();
        var asked = 0;
        app.Get<Host.Together.Approvals>().Changed += () => asked++;
        app.Get<MachineDirectory>().AddManual("127.0.0.250:2222", "Z1");
        var setup = await Create(app);
        var file = await AddFile(app, setup);
        var queue = app.Get<QueueRepository>();
        var entry = queue.Insert("127.0.0.250:2222", 1, setup, byFile ? file : null, byFile ? null : "copy.nc", byFile ? null : "copy.nc", null, 1, DateTime.UtcNow);
        if (done) queue.UpdateState(entry, QueueEntryState.Done, 1, null, null);
        await app.AiOk("delete_setup_file", new { file });
        await app.AiOk("delete_setup", new { setup });

        Assert.Contains("queue of Z1", await app.AiRefused("delete_setup_forever", new { setup }));
        Assert.Contains("queue of Z1", await app.Refused("delete_setup_forever", new { setup }));
        if (byFile) Assert.Contains("queue of Z1", await app.Refused("delete_setup_file_forever", new { file }));

        Assert.Equal(0, asked);
        Assert.NotNull(app.Get<SetupLibrary>().FindFile(file));
        Assert.Single(Directory.GetFiles(app.Get<SetupLibrary>().Directory));
        queue.Remove(entry);
        await app.Ok("delete_setup_forever", new { setup });
    }

    [Fact]
    public async Task EveryChangeIsAnnouncedToTheOpenPages()
    {
        await using var app = McpTestApp.Start();
        var changes = 0;
        app.Get<SetupLibrary>().Changed += () => changes++;
        async Task Announced(Func<Task> step)
        {
            var before = changes;
            await step();
            Assert.True(changes > before);
        }

        long setup = 0, file = 0;
        await Announced(async () => setup = await Create(app));
        await Announced(async () => file = await AddFile(app, setup));
        await Announced(() => app.AiOk("edit_setup", new { setup, notes = "x" }));
        await Announced(() => app.AiOk("set_setup_options", new { setup, options = new { timelapse = true } }));
        await Announced(() => app.Ok("replace_setup_file", new { file, path = FileOnDisk(app) }));
        await Announced(() => app.AiOk("delete_setup_file", new { file }));
        await Announced(() => app.AiOk("restore_setup_file", new { file }));
        await Announced(() => app.AiOk("delete_setup_file", new { file }));
        await Announced(() => app.Ok("delete_setup_file_forever", new { file }));
        await Announced(() => app.AiOk("delete_setup", new { setup }));
        await Announced(() => app.AiOk("restore_setup", new { setup }));
        await Announced(() => app.AiOk("delete_setup", new { setup }));
        await Announced(() => app.Ok("delete_setup_forever", new { setup }));
    }
}
