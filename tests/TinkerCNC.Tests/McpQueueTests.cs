using System.Text;
using TinkerCNC.Host;
using TinkerCNC.Host.Together;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.MCP;
using TinkerCNC.Programs;
using TinkerCNC.Queue;

namespace TinkerCNC.Tests;

/// <summary>
/// The tools of the queue without a machine: its entries are data. What starts, goes on and stops needs a machine and
/// is tried against the simulator; here it is only refused.
/// </summary>
public sealed class McpQueueTests : IAsyncLifetime
{
    private const string Machine = "10.0.0.7";
    private const string Other = "10.0.0.8";

    private readonly McpTestApp _app = McpTestApp.Start();
    private Setup _coasters = null!;
    private SetupFile _top = null!;
    private SetupFile _bottom = null!;

    public async Task InitializeAsync()
    {
        await _app.Ok("add_machine", new { address = "10.0.0.7", name = "Shop" });
        await _app.Ok("add_machine", new { address = "10.0.0.8", name = "Attic" });
        _coasters = Library.Create("Coasters", "", new JobStartOptions { ScanMargin = true });
        _top = Library.AddFile(_coasters.Id, "top.nc", OfflineJobControl.TwoTools);
        _bottom = Library.AddFile(_coasters.Id, "bottom.nc", OfflineJobControl.Piece);
    }

    public Task DisposeAsync() => _app.DisposeAsync().AsTask();

    private SetupLibrary Library => _app.Get<SetupLibrary>();

    private JobQueue Queue(string machine = Machine) => _app.Get<JobQueues>().Get(_app.Get<MachineSessionManager>().Find(machine)!);

    private async Task<long> Add(SetupFile file, int repeat = 1, string machine = Machine) =>
        (await _app.Ok("add_to_queue", new { machine, file = file.Id, repeat })).GetProperty("entry").GetInt64();

    private async Task<string> Order() =>
        string.Join(' ', (await _app.Ok("list_queue", new { machine = Machine })).Items("entries").Select(e => $"{e.Text("file")}@{e.Text("place")}"));

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_app.Temp.Root, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>What a run leaves behind that needs a machine: the entry as the queue stores it.</summary>
    private void Store(long entry, QueueEntryState state, int done = 0, string? error = null, int? operation = null)
    {
        _app.Get<QueueRepository>().UpdateState(entry, state, done, error, operation);
        Library.Edit(_coasters.Id, _coasters.Name, "changed"); // the queue reads its entries again
    }

    [Fact]
    public async Task WhatIsAddedStandsInTheQueueInOrder()
    {
        var first = await Add(_top, repeat: 3);
        var second = await _app.AiOk("add_to_queue", new { machine = "Shop", file = _bottom.Id });

        var queue = await _app.Ok("list_queue", new { machine = Machine });

        Assert.Equal((Machine, "bottom.nc", 1.0, 2.0), (second.Text("machine"), second.Text("file"), second.Number("repeat"), second.Number("place")));
        Assert.Equal(("ready", false, false), (queue.Text("state"), queue.Flag("running"), queue.Flag("waits_for_the_go")));
        Assert.Equal((4.0, 0.0, 4.0), (queue.Number("jobs.total"), queue.Number("jobs.done"), queue.Number("jobs.waiting")));
        Assert.Equal(2, queue.Items("entries").Count);
        Assert.Equal(first, queue.Number("entries.0.id"));
        Assert.Equal(("top.nc", "Coasters", "pending"), (queue.Text("entries.0.file"), queue.Text("entries.0.setup_name"), queue.Text("entries.0.state")));
        Assert.Equal((3.0, 0.0), (queue.Number("entries.0.repeat"), queue.Number("entries.0.done")));
        Assert.Empty((await _app.Ok("list_queue", new { machine = Other })).Items("entries"));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-4, 1)]
    [InlineData(5000, JobQueue.MaxRepeat)]
    public async Task RunsOutsideTheLimitsAreTakenAsTheNearest(int asked, int taken)
    {
        var added = await _app.AiOk("add_to_queue", new { machine = Machine, file = _top.Id, repeat = asked });
        var entry = added.GetProperty("entry").GetInt64();
        await _app.AiOk("set_queue_repeat", new { machine = Machine, entry, repeat = 7 });
        var set = await _app.AiOk("set_queue_repeat", new { machine = Machine, entry, repeat = asked });

        Assert.Equal((double)taken, added.Number("repeat"));
        Assert.Equal((double)taken, set.Number("repeat"));
    }

    [Fact]
    public async Task ASetupsFileThatCannotRunIsRefused()
    {
        var byHand = Library.Create("By hand", "", new JobStartOptions { WorkOrigin = WorkOriginChoice.HeadPosition });
        var placed = Library.AddFile(byHand.Id, "placed.nc", OfflineJobControl.Piece);
        Library.DeleteFile(_top.Id);
        File.Delete(Library.PathOf(_bottom));

        Assert.Contains("takes the work origin from where the head is", await _app.AiRefused("add_to_queue", new { machine = Machine, file = placed.Id }));
        Assert.Contains("was deleted from the setup", await _app.AiRefused("add_to_queue", new { machine = Machine, file = _top.Id }));
        Assert.Contains("\"bottom.nc\" is missing", await _app.AiRefused("add_to_queue", new { machine = Machine, file = _bottom.Id }));
        Assert.Contains("no longer exists", await _app.AiRefused("add_to_queue", new { machine = Machine, file = 999 }));
        Assert.Empty(Queue().Items);
    }

    [Fact]
    public async Task AFileFromThisComputerIsQueuedByteForByte()
    {
        byte[] content = [.. Encoding.UTF8.GetBytes("G21\r\n("), 0xE9, 0xFF, 0x00, .. Encoding.UTF8.GetBytes(")\nG0 X1")]; // no valid UTF-8, no last line break
        var path = Write("upload-1.tap", content);

        var added = await _app.Ok("add_file_to_queue", new { machine = Machine, setup = _coasters.Id, path, name = "sign.nc", repeat = 2 });
        var unnamed = await _app.Ok("add_file_to_queue", new { machine = Machine, setup = _coasters.Id, path });
        File.Delete(path);

        var entry = Queue().Items[0].Entry;
        Assert.Equal(("sign.nc", 2.0), (added.Text("file"), added.Number("repeat")));
        Assert.Equal("upload-1.tap", unnamed.Text("file"));
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(_app.Temp.Paths.QueuedFiles, entry.StoredFile!)));
        Assert.Equal(GCodeCache.Md5Of(content), entry.Md5);
        Assert.True((await _app.Ok("list_queue", new { machine = Machine })).Flag("entries.0.copy_for_these_runs_only"));
    }

    [Fact]
    public async Task AFileThatCannotBeTakenIsRefusedInWords()
    {
        var large = Path.Combine(_app.Temp.Root, "large.nc");
        using (var file = File.Create(large)) file.SetLength(100L * 1024 * 1024 + 1);

        Task<string> Refused(string path) => _app.AiRefused("add_file_to_queue", new { machine = Machine, setup = _coasters.Id, path });

        Assert.Contains("There is no file", await Refused(Path.Combine(_app.Temp.Root, "nope.nc")));
        Assert.Contains("There is no file", await Refused(_app.Temp.Root));
        Assert.Contains("There is no file", await Refused("part.nc"));
        Assert.Contains("larger than 100 MB", await Refused(large));
        Assert.Contains("That setup no longer exists", await _app.AiRefused("add_file_to_queue", new { machine = Machine, setup = 999, path = Write("a.nc", OfflineJobControl.Piece) }));
        Assert.Empty(Queue().Items);
        Assert.Empty(Directory.GetFiles(_app.Temp.Paths.QueuedFiles));
    }

    [Fact]
    public async Task AWaitingEntryMovesByOneOrToAPlaceAndTheOthersKeepTheirOrder()
    {
        var a = await Add(_top);
        await Add(_bottom);
        var third = Library.AddFile(_coasters.Id, "c.nc", OfflineJobControl.Piece);
        var c = await Add(third);

        var up = await _app.AiOk("move_queue_entry", new { machine = Machine, entry = c, direction = "up" });
        Assert.Equal((true, 2.0), (up.Flag("moved"), up.Number("place")));
        Assert.Equal("top.nc@1 c.nc@2 bottom.nc@3", await Order());

        await _app.AiOk("move_queue_entry", new { machine = Machine, entry = a, place = 3 });
        Assert.Equal("c.nc@1 bottom.nc@2 top.nc@3", await Order());

        var past = await _app.AiOk("move_queue_entry", new { machine = Machine, entry = a, direction = "down" });
        Assert.Equal((false, 3.0), (past.Flag("moved"), past.Number("place")));
        Assert.Contains("There is no place 4", await _app.AiRefused("move_queue_entry", new { machine = Machine, entry = a, place = 4 }));
        Assert.Contains("one of the two", await _app.AiRefused("move_queue_entry", new { machine = Machine, entry = a }));
        Assert.Contains("one of the two", await _app.AiRefused("move_queue_entry", new { machine = Machine, entry = a, place = 1, direction = "up" }));
        Assert.Equal("c.nc@1 bottom.nc@2 top.nc@3", await Order());
    }

    [Fact]
    public async Task AFailedEntryIsRetriedFromItsBeginningOrFromAnOperation()
    {
        var entry = await Add(_top, repeat: 2);
        Assert.Contains("Only a failed entry", await _app.AiRefused("retry_queue_entry", new { machine = Machine, entry }));
        Store(entry, QueueEntryState.Failed, done: 1, "Stopped.", operation: 1);

        var failed = await _app.AiOk("list_queue", new { machine = Machine });
        Assert.Equal(("failed", "Stopped.", 1.0), (failed.Text("entries.0.state"), failed.Text("entries.0.error"), failed.Number("entries.0.interrupted_at_operation")));
        Assert.Contains("Retry it first", await _app.AiRefused("set_queue_repeat", new { machine = Machine, entry, repeat = 5 }));
        Assert.Contains("Only an entry that waits", await _app.AiRefused("move_queue_entry", new { machine = Machine, entry, direction = "up" }));
        Assert.Contains("no such operation", await _app.AiRefused("retry_queue_entry", new { machine = Machine, entry, from_operation = 2 }));
        Assert.Contains("no such operation", await _app.AiRefused("retry_queue_entry", new { machine = Machine, entry, from_operation = -1 }));

        Assert.Equal(1.0, (await _app.AiOk("retry_queue_entry", new { machine = Machine, entry, from_operation = 1 })).Number("begins_at_operation"));
        var waiting = await _app.AiOk("list_queue", new { machine = Machine });
        Assert.Equal(("pending", 1.0, 1.0), (waiting.Text("entries.0.state"), waiting.Number("entries.0.done"), waiting.Number("entries.0.begins_at_operation")));

        Store(entry, QueueEntryState.Failed, done: 1, "Stopped.", operation: 1);
        Assert.Equal(0.0, (await _app.AiOk("retry_queue_entry", new { machine = Machine, entry })).Number("begins_at_operation"));
        Assert.Null(Queue().Items[0].Entry.RestartSegment);
    }

    [Fact]
    public async Task AnEntryIsReadWithItsOptionsAndTheOperationsOfItsFile()
    {
        var entry = await Add(_top);

        var read = await _app.AiOk("get_queue_entry", new { machine = Machine, entry });

        Assert.Equal(("top.nc", "the setup's", true), (read.Text("entry.file"), read.Text("options_are"), read.Flag("options.scan_margin")));
        Assert.Equal(["0:T1:2", "1:T2:7"], read.Items("operations").Select(o => $"{o.Text("operation")}:T{o.Text("tool")}:{o.Text("start_line")}"));
        Assert.Contains("That entry is gone", await _app.AiRefused("get_queue_entry", new { machine = Machine, entry = 999 }));
    }

    [Fact]
    public async Task ACopyIsKeptInItsSetupOrGoesWithItsEntry()
    {
        var path = Write("sign.nc", OfflineJobControl.Piece);
        async Task<long> Copy() => (await _app.Ok("add_file_to_queue", new { machine = Machine, setup = _coasters.Id, path })).GetProperty("entry").GetInt64();
        var (kept, removed) = (await Copy(), await Copy());

        var answer = await _app.AiOk("keep_queue_entry", new { machine = Machine, entry = kept });
        // Its file goes with it and is kept nowhere else: an AI needs the user's click for that one.
        Assert.Contains("needs the user's click", await _app.AiRefused("remove_queue_entry", new { machine = Machine, entry = removed }));
        Assert.Equal(2, Queue().Items.Count);
        _app.OpenDashboard(answer: true);
        var gone = await _app.AiOk("remove_queue_entry", new { machine = Machine, entry = removed });

        var file = Library.GetFile(answer.GetProperty("file").GetInt64());
        Assert.Equal((_coasters.Id, "sign.nc"), (file.SetupId, file.OriginalFileName));
        Assert.Contains("already", await _app.AiRefused("keep_queue_entry", new { machine = Machine, entry = kept }));
        Assert.Equal((true, 1.0), (gone.Flag("copy_deleted"), gone.Number("entries")));
        Assert.Empty(Directory.GetFiles(_app.Temp.Paths.QueuedFiles));
        Assert.True(File.Exists(path));
        Assert.Contains("That entry is gone", await _app.AiRefused("remove_queue_entry", new { machine = Machine, entry = removed }));
    }

    [Fact]
    public async Task AnEntryOfASetupsFileIsTakenOutWithoutAsking()
    {
        var entry = await Add(_top);

        var gone = await _app.AiOk("remove_queue_entry", new { machine = Machine, entry }); // no dashboard is open

        Assert.Equal((false, 0.0), (gone.Flag("copy_deleted"), gone.Number("entries")));
        Assert.True(File.Exists(Library.PathOf(_top)));
    }

    // The ids count over all machines: one machine's queue must not reach into another's, where the job may be running.
    [Fact]
    public async Task AnEntryOfAnotherMachineIsNotThisQueuesToChange()
    {
        var entry = await Add(_top, repeat: 2, machine: Other);
        await Add(_top);

        foreach (var (tool, arguments) in new (string, object)[]
        {
            ("remove_queue_entry", new { machine = Machine, entry }), ("move_queue_entry", new { machine = Machine, entry, place = 1 }),
            ("set_queue_repeat", new { machine = Machine, entry, repeat = 9 }), ("retry_queue_entry", new { machine = Machine, entry }),
            ("keep_queue_entry", new { machine = Machine, entry }), ("get_queue_entry", new { machine = Machine, entry }),
        })
            Assert.Contains("That entry is gone", await _app.AiRefused(tool, arguments));

        Assert.Throws<QueueException>(() => Queue().Remove(entry)); // also without a tool in front of it
        Assert.Equal((entry, 2), (Queue(Other).Items.Single().Entry.Id, Queue(Other).Items.Single().Entry.Repeat));
    }

    [Fact]
    public async Task AnEntryWhoseRunsAreDoneIsCountedAndNoLongerChanged()
    {
        var entry = await Add(_top, repeat: 2);
        Store(entry, QueueEntryState.Done, done: 2);

        var queue = await _app.AiOk("list_queue", new { machine = Machine });

        Assert.Empty(queue.Items("entries"));
        Assert.Equal((1.0, 2.0), (queue.Number("entries_done"), queue.Number("jobs.done")));
        Assert.Contains("Every run of that entry is done", await _app.AiRefused("remove_queue_entry", new { machine = Machine, entry }));
        Assert.Contains("Every run of that entry is done", await _app.AiRefused("set_queue_repeat", new { machine = Machine, entry, repeat = 5 }));
        Assert.Equal(2, Queue().JobsDone);
    }

    [Fact]
    public async Task ClearingIsTheUsersClickAndSaysWhatIsLost()
    {
        Assert.Equal("The queue is empty.", await _app.Refused("clear_queue", new { machine = Machine }));
        await Add(_top);
        await _app.Ok("add_file_to_queue", new { machine = Machine, setup = _coasters.Id, path = Write("sign.nc", OfflineJobControl.Piece) });
        Assert.Contains("no TinkerCNC dashboard is open", await _app.AiRefused("clear_queue", new { machine = Machine }));

        Approval? asked = null;
        var approvals = _app.Get<Approvals>();
        approvals.Changed += () => asked ??= approvals.Open.FirstOrDefault();
        _app.OpenDashboard(answer: true);
        var cleared = await _app.AiOk("clear_queue", new { machine = Machine });

        Assert.True(asked!.ForGood);
        Assert.Equal(["2 entries are taken out of the queue.", "1 file is a copy that only the queue has; it is deleted."], asked.Wording!.Select(w => w.ToString()));
        Assert.Equal((2.0, 0.0), (cleared.Number("removed"), cleared.Number("entries")));
        Assert.Empty(Directory.GetFiles(_app.Temp.Paths.QueuedFiles));
        Assert.True(File.Exists(Library.PathOf(_top)));
    }

    [Fact]
    public async Task AYesThatNoLongerFitsTheQueueIsNotUsed()
    {
        await Add(_top);
        _app.OpenDashboard();
        var approvals = _app.Get<Approvals>();

        var clearing = _app.AiRefused("clear_queue", new { machine = Machine });
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        await Add(_bottom); // the user goes on working while the question is open
        approvals.Answer(approvals.Open.Single().Id, true);

        Assert.Contains("the queue changed while the user was asked", await clearing);
        Assert.Equal("top.nc@1 bottom.nc@2", await Order());
    }

    // What cannot be done anyway is refused before anybody is asked: nobody answers here, so a question would hang.
    [Fact]
    public async Task WhatNeedsTheMachineIsRefusedBeforeTheUserIsAsked()
    {
        await Add(_top);
        _app.OpenDashboard();

        Assert.Equal("The machine is not connected.", await _app.AiRefused("start_queue", new { machine = Machine }));
        Assert.Equal("The machine is not connected.", await _app.AiRefused("resume_queue", new { machine = Machine }));
        Assert.Equal("The queue is not running.", await _app.AiRefused("stop_queue", new { machine = Machine }));
        Assert.Empty(_app.Get<Approvals>().Open);
        Assert.False(Queue().Running);
    }

    [Fact]
    public async Task TheDashboardGetsTheQueuesOwnReason()
    {
        var answer = await _app.Call("start_queue", new { machine = Machine });

        Assert.Equal("Machine.NotConnected", Assert.IsType<QueueException>(answer.Error).Text.Key);
    }

    [Fact]
    public async Task WhatWasDoneIsNotedAndWhatChangedNothingIsNot()
    {
        var entry = await Add(_top, repeat: 3);
        await _app.AiOk("set_queue_repeat", new { machine = Machine, entry, repeat = 3 });
        await _app.AiOk("move_queue_entry", new { machine = Machine, entry, place = 1 });
        await _app.AiOk("set_queue_repeat", new { machine = Machine, entry, repeat = 2 });

        Assert.Equal(["Add to the queue: top.nc × 3", "Set the runs of Coasters · top.nc: 2"], _app.Get<WorkLog>().Last(2).Select(h => h.What.ToString()));
    }

    [Fact]
    public async Task OpenDashboardsHearOfAChangeAtOnce()
    {
        var entry = await Add(_top);
        var heard = 0;
        Queue().Changed += () => heard++;

        await _app.AiOk("add_to_queue", new { machine = Machine, file = _bottom.Id });
        await _app.AiOk("move_queue_entry", new { machine = Machine, entry, direction = "down" });

        Assert.Equal(2, heard);
    }
}
