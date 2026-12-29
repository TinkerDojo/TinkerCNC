using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using TinkerCNC.Host;
using TinkerCNC.Host.Together;
using TinkerCNC.Localization;
using TinkerCNC.Protocol;

namespace TinkerCNC.Tests;

/// <summary>
/// The controls, the air, the console and the list of machines as tools: what an AI and the dashboard are refused, whose
/// step each is, and that a step which was not allowed sends nothing.
/// </summary>
public sealed class McpControlTests
{
    private const string Shop = "10.0.0.7:2222";
    private const string Idle = "<Idle|MPos:-100,-120,-10,0|WPos:85,70,50,0>";
    private const string Running = "<Run|MPos:-100,-120,-60,0|WPos:85,70,0,0|P:42,10,5>";
    private const string Dwelling = "<Idle|MPos:-100,-120,-60,0|WPos:85,70,0,0|P:42,10,5>";

    // ---------- without a machine ----------

    [Theory]
    [InlineData("resume_machine")]
    [InlineData("unlock_machine")]
    [InlineData("reset_machine")]
    [InlineData("start_air")]
    [InlineData("stop_air")]
    [InlineData("start_bed_cleaning")]
    [InlineData("stop_bed_cleaning")]
    public async Task AControlNeedsTheMachineConnected(string tool)
    {
        await using var app = McpTestApp.Start();
        await app.Ok("add_machine", new { address = Shop, name = "Shop" });

        Assert.Contains("Shop is not connected", await app.Refused(tool, new { machine = "Shop" }));
    }

    [Fact]
    public async Task TheConsoleGivesTheLastLinesOfTheKindsAskedFor()
    {
        await using var app = McpTestApp.Start();
        var session = app.Get<MachineSessionManager>().GetOrCreate(Shop, "Shop");
        for (var i = 1; i <= 5; i++) session.Note($"note {i}");

        var last = await app.AiOk("get_console", new { machine = Shop, last = 2 });
        var before = await app.AiOk("get_console", new { machine = Shop, last = 2, skip = 2 });
        var alarms = await app.AiOk("get_console", new { machine = Shop, kinds = new[] { "alarm", "error" } });
        var later = await app.AiOk("get_console", new { machine = Shop, since = DateTime.UtcNow.AddMinutes(1) });

        Assert.Equal(["note 4", "note 5"], last.Items("lines").Select(l => l.Text("text")));
        Assert.Equal("system", last.Text("lines.0.kind"));
        Assert.Equal(5, last.Number("matching"));
        Assert.Equal(["note 2", "note 3"], before.Items("lines").Select(l => l.Text("text")));
        Assert.Empty(alarms.Items("lines"));
        Assert.Empty(later.Items("lines"));
    }

    [Fact]
    public async Task TheConsoleIsClearedAndItsStatusReportsSwitchedForEveryDashboard()
    {
        await using var app = McpTestApp.Start();
        var session = app.Get<MachineSessionManager>().GetOrCreate(Shop, "Shop");
        session.Note("something");
        var changes = 0;
        session.Changed += () => changes++;

        await app.Ok("set_console_status_reports", new { machine = Shop, on = true });
        Assert.True(session.LogStatusReports);
        Assert.Equal(1, changes); // the other dashboards are told

        Assert.Equal(1, (await app.Ok("clear_console", new { machine = Shop })).Number("cleared"));
        Assert.Empty(session.Log);

        await app.AiOk("clear_console", new { machine = Shop });
        Assert.Equal("Claude (AI): Clear the console", Assert.Single(session.Log).Text); // who did it still stands there
    }

    [Fact]
    public async Task OfTwoEntriesWithOneAddressTheNamedOneIsRemoved()
    {
        await using var app = McpTestApp.Start();
        await app.Ok("add_machine", new { address = Shop, name = "Bench" });
        await app.Ok("add_machine", new { address = Shop, name = "Shop" });

        await app.Ok("remove_machine", new { machine = "Shop" });

        Assert.Equal("Bench", Assert.Single(app.Get<MachineDirectory>().All).Name);
        Assert.Contains("no machine \"Attic\"", await app.Refused("remove_machine", new { machine = "Attic" }));
    }

    [Fact]
    public async Task AMachineThatIsOnlyFoundOnTheNetworkCannotBeRemoved()
    {
        await using var app = McpTestApp.Start();
        var found = new TinkerCNC.Discovery.DiscoveredMachine("Shop", "10.0.0.7", 2222, false, null, new IPEndPoint(IPAddress.Parse("10.0.0.7"), 3333));
        app.Get<MachineDirectory>().ReportDiscovered(found);

        var answer = await app.Call("remove_machine", new { machine = "Shop" });

        Assert.Equal("Machine.NotAddedByHand", Assert.IsAssignableFrom<ILocalizedException>(answer.Error).Text.Key);
        Assert.Single(app.Get<MachineDirectory>().All);
    }

    // ---------- with a machine that answers ----------

    [Fact]
    public async Task AnAisStepWithoutADashboardOrDeclinedSendsNothing()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        (string Tool, object Arguments)[] steps =
        [
            ("resume_machine", new { machine = machine.Address }),
            ("home_machine", new { machine = machine.Address }),
            ("unlock_machine", new { machine = machine.Address }),
            ("jog_machine", new { machine = machine.Address, x = 5 }),
            ("move_machine", new { machine = machine.Address, coordinates = "machine", x = -50 }),
            ("start_air", new { machine = machine.Address }),
            ("start_bed_cleaning", new { machine = machine.Address }),
            ("send_command", new { machine = machine.Address, command = "diagnose" }),
        ];

        foreach (var (tool, arguments) in steps) Assert.Contains("no TinkerCNC dashboard is open", await app.AiRefused(tool, arguments));
        app.OpenDashboard(answer: false);
        foreach (var (tool, arguments) in steps) Assert.Contains("The user declined", await app.AiRefused(tool, arguments));

        Assert.Empty(machine.Sent);
    }

    [Fact]
    public async Task WhatTheUserAllowsIsSent()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard(answer: true);

        await app.AiOk("jog_machine", new { machine = machine.Address, x = -10, z = 0.5 });
        await app.AiOk("move_machine", new { machine = machine.Address, coordinates = "work", x = 95 });
        await app.AiOk("send_command", new { machine = machine.Address, command = " M5 " });

        await PresenceTests.WaitFor(() => machine.Sent.Contains("M5"));
        Assert.Equal(["G21", "G91 G0 X-10 Z0.5", "G90", "G21", "G90", "G53 G0 Z-3", "G53 G0 X-90 Y-120", "M5"], machine.Sent);
    }

    [Fact]
    public async Task TheQuestionForAJogSaysWhereToAndFromWhere()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard();
        var approvals = app.Get<Approvals>();

        var asking = app.Call("jog_machine", new { machine = machine.Address, x = 150, z = -2.5 }, McpTestApp.Ai);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        var question = approvals.Open.Single();
        approvals.Answer(question.Id, false);
        await asking;

        Assert.Equal("Jog: X +150 mm, Z -2.5 mm", question.What.ToString());
        Assert.Equal(
        [
            "X: 150 mm to the right.",
            "Z: 2.5 mm down.",
            "The head is now at X 85, Y 70, Z 50 (work coordinates).",
            "This ends outside the machine's travel (X from -207 to 0, machine coordinates).",
        ], question.Wording!.Select(line => line.ToString()));
    }

    [Theory]
    [InlineData(Running)]
    [InlineData(Dwelling)]
    [InlineData("<Alarm|MPos:0,0,0,0>")]
    [InlineData("<Hold|MPos:0,0,0,0>")]
    public async Task WhileTheMachineIsNotFreeItIsNotMovedByHandWhoeverAsks(string status)
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard(answer: true);
        await machine.ReportAsync(status);

        foreach (var actor in new[] { Actor.User, McpTestApp.Ai })
        {
            await app.Refused("jog_machine", new { machine = machine.Address, x = 1 }, actor);
            await app.Refused("move_machine", new { machine = machine.Address, coordinates = "machine", x = -50 }, actor);
            await app.Refused("start_air", new { machine = machine.Address }, actor);
        }

        Assert.Empty(machine.Sent);
    }

    [Fact]
    public async Task ArgumentsThatMoveNothingOrHideSomethingAreRefused()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard(answer: true);
        async Task<string?> Reason(string tool, object arguments) => ((await app.Call(tool, arguments, McpTestApp.Ai)).Error as ILocalizedException)?.Text.Key;

        Assert.Equal("Jog.NoDistance", await Reason("jog_machine", new { machine = machine.Address }));
        Assert.Equal("Jog.NoDistance", await Reason("jog_machine", new { machine = machine.Address, x = 0.0001 }));
        Assert.Equal("Jog.NoDistance", await Reason("jog_machine", new { machine = machine.Address, x = "NaN" }));
        Assert.Equal("GoTo.NoTarget", await Reason("move_machine", new { machine = machine.Address, coordinates = "work" }));
        Assert.Equal("GoTo.OutOfRange", await Reason("move_machine", new { machine = machine.Address, coordinates = "machine", x = 5 }));
        Assert.Equal("GoTo.OutOfRange", await Reason("move_machine", new { machine = machine.Address, coordinates = "machine", x = "NaN" }));
        Assert.Equal("Command.Empty", await Reason("send_command", new { machine = machine.Address, command = "  " }));
        Assert.Equal("Command.NotOneLine", await Reason("send_command", new { machine = machine.Address, command = "diagnose\nM3 S12000" }));
        Assert.Equal("Command.NotOneLine", await Reason("send_command", new { machine = machine.Address, command = "M5\u202e 3M" }));
        Assert.Equal("Bed.Passes", await Reason("start_bed_cleaning", new { machine = machine.Address, passes = 0 }));
        Assert.Equal("Bed.Passes", await Reason("start_bed_cleaning", new { machine = machine.Address, passes = BedCleaning.MaxPasses + 1 }));
        Assert.Equal("Bed.NotRunning", await Reason("stop_bed_cleaning", new { machine = machine.Address }));
        Assert.Equal("Air.OffAlready", await Reason("stop_air", new { machine = machine.Address }));
        Assert.Empty(machine.Sent);
    }

    [Fact]
    public async Task TheAirIsSwitchedOnOnceAndOff()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);

        Assert.True((await app.Ok("start_air", new { machine = machine.Address })).Flag("on"));
        Assert.Contains("on already", await app.Refused("start_air", new { machine = machine.Address }));
        Assert.True((await app.AiOk("get_air", new { machine = machine.Address })).Flag("on"));
        Assert.False((await app.AiOk("stop_air", new { machine = machine.Address })).Flag("on"));

        await PresenceTests.WaitFor(() => machine.Sent.Count == 2);
    }

    [Theory]
    [InlineData(Idle, false)]
    [InlineData(Running, true)]
    [InlineData(Dwelling, true)]
    public async Task TheQuestionForABedCleaningSaysWhenAProgramIsPausedForIt(string status, bool pauses)
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard();
        await machine.ReportAsync(status);
        var approvals = app.Get<Approvals>();

        var asking = app.Call("start_bed_cleaning", new { machine = machine.Address, passes = 2 }, McpTestApp.Ai);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        var question = approvals.Open.Single();
        approvals.Answer(question.Id, false);
        await asking;

        Assert.Equal("Clean bed: 2×", question.What.ToString());
        Assert.Equal(pauses, question.Wording!.Any(line => line.Key == "Ask.CleanBedInJob"));
    }

    [Fact]
    public async Task ACleaningThatWasAllowedWithoutAProgramDoesNotPauseOneThatStartedMeanwhile()
    {
        await using var app = McpTestApp.Start();
        await using var machine = await FakeMachine.ConnectAsync(app, Idle);
        app.OpenDashboard();
        var approvals = app.Get<Approvals>();

        var asking = app.Call("start_bed_cleaning", new { machine = machine.Address }, McpTestApp.Ai);
        await PresenceTests.WaitFor(() => approvals.Open.Count == 1);
        await machine.ReportAsync(Running);
        approvals.Answer(approvals.Open.Single().Id, true);

        Assert.Equal("Bed.ProgramStarted", ((await asking).Error as ILocalizedException)?.Text.Key);
        Assert.Empty(machine.Sent);
    }

    /// <summary>
    /// A machine as far as these tests need one: it reports the state it is given, knows its travel, and remembers the
    /// commands it was sent (the app's own questions, for its settings and its program, left out).
    /// </summary>
    private sealed class FakeMachine : IAsyncDisposable
    {
        private static readonly Dictionary<string, string> Config = new()
        {
            ["soft_endstop.x_min"] = "-207", ["soft_endstop.y_min"] = "-206", ["soft_endstop.z_min"] = "-102", ["coordinate.clearance_z"] = "-3",
        };

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ConcurrentQueue<string> _sent = new();
        private readonly MachineSession _session;
        private volatile string _status;

        private FakeMachine(McpTestApp app, string status)
        {
            _status = status;
            _listener.Start();
            Address = $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _session = app.Get<MachineSessionManager>().GetOrCreate(Address, "Fake");
            _ = ServeAsync();
        }

        public string Address { get; }

        public IReadOnlyList<string> Sent => [.. _sent];

        /// <summary>Connected, with its travel and its first status known.</summary>
        public static async Task<FakeMachine> ConnectAsync(McpTestApp app, string status)
        {
            var machine = new FakeMachine(app, status);
            await app.Ok("connect_machine", new { machine = machine.Address });
            await PresenceTests.WaitFor(() => machine._session.Limits.Travel is not null && machine._session.Status is not null);
            return machine;
        }

        /// <summary>Reports another state from now on; returns once the app knows it.</summary>
        public Task ReportAsync(string status)
        {
            _status = status;
            return PresenceTests.WaitFor(() => _session.Status?.Raw == StatusReport.Parse(status).Raw);
        }

        private async Task ServeAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var reader = new PacketReader();
            var buffer = new byte[4096];
            while (await stream.ReadAsync(buffer) is var read and > 0)
            {
                foreach (var packet in reader.Feed(buffer.AsSpan(0, read)))
                {
                    if (Answer(packet) is { } answer) await stream.WriteAsync(answer.Encode());
                }
            }
        }

        private Packet? Answer(Packet packet)
        {
            if (packet is { Type: PacketType.ControlSingle, Text: "?" }) return Packet.FromText(PacketType.Status, _status);
            if (packet.Type == PacketType.FileQuery) return Packet.FromText(PacketType.FileQuery, ""); // asked when a program runs: it names none
            const string get = "config-get sd ";
            if (!packet.Text.StartsWith(get, StringComparison.Ordinal))
            {
                _sent.Enqueue(packet.Text);
                return null;
            }
            var key = packet.Text[get.Length..].Trim();
            return Packet.FromText(PacketType.NormalInfo, Config.TryGetValue(key, out var value) ? $"sd: {key} is set to {value}" : $"sd: {key} is not in config");
        }

        public ValueTask DisposeAsync()
        {
            _listener.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
