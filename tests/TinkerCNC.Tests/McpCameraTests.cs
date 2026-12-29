using ModelContextProtocol.Protocol;
using TinkerCNC.Host;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>The tools of the camera and the recordings, without a camera: its frames are put in by hand.</summary>
public sealed class McpCameraTests
{
    private const string Address = "127.0.0.1:2222"; // no camera answers there
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 0xFF, 0xD9];

    private static async Task<McpTestApp> WithMachineAsync()
    {
        var app = McpTestApp.Start();
        await app.Ok("add_machine", new { address = Address, name = "Shop mill" });
        return app;
    }

    // As the camera's own thread does it.
    private static void Show(McpTestApp app, byte[] frame) => app.Get<FrameHub>().Publish(CameraService.SourceIdFor("127.0.0.1"), frame);

    private static string Keep(McpTestApp app, string file, int bytes = 5)
    {
        var folder = app.Get<RecordingStore>().Directory;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public async Task ACameraThatIsOffSaysSoAndShowsNoPicture()
    {
        await using var app = await WithMachineAsync();

        var camera = await app.AiOk("get_camera", new { machine = "Shop mill" });

        Assert.Equal(Address, camera.Text("machine"));
        Assert.False(camera.Flag("running"));
        Assert.Null(camera.At("recording"));
        Assert.False(camera.Flag("job_timelapse.recording"));
        Assert.Contains("The camera is off", await app.AiRefused("get_camera_picture", new { machine = Address }));
        Assert.Contains("The camera is off", await app.AiRefused("save_snapshot", new { machine = Address }));
        Assert.Contains("There is no machine", await app.AiRefused("start_camera", new { machine = "nope" }));
    }

    [Fact]
    public async Task AnAiSwitchesTheCameraOnAndOffWithoutAsking()
    {
        await using var app = await WithMachineAsync();

        var on = await app.AiOk("start_camera", new { machine = Address });
        var early = await app.AiRefused("get_camera_picture", new { machine = Address });
        await app.AiOk("start_camera", new { machine = Address }); // it is on already: nothing happened
        var off = await app.AiOk("stop_camera", new { machine = Address });

        Assert.True(on.Flag("running"));
        Assert.Contains("has not sent a picture yet", early);
        Assert.False(off.Flag("running"));
        Assert.False(app.Get<CameraService>().Get("127.0.0.1").Running);
        Assert.Equal(["Start camera", "Stop camera"], app.Get<WorkLog>().Last(9).Where(h => h.ActorId == McpTestApp.Ai.Id).Select(h => h.What.ToString()));
    }

    [Fact]
    public async Task ThePictureComesAsAnImageAnAiCanLookAt()
    {
        await using var app = await WithMachineAsync();
        Show(app, Jpeg);

        var answer = (await app.Call("get_camera_picture", new { machine = Address }, McpTestApp.Ai)).Result;
        var client = await app.ConnectAsync("claude-code");
        app.Get<TinkerCNC.Host.Together.Presence>().Leave(McpTestApp.Ai.Id);
        var sent = await client.AskAsync("tools/call", new { name = "get_camera_picture", arguments = new { machine = Address } });

        var image = Assert.Single(answer.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/jpeg", image.MimeType);
        Assert.Contains("\"size_bytes\":9", Workspace.TextOf(answer));
        Assert.Equal("image", sent.Text("content.1.type"));
        Assert.Equal(Jpeg, Convert.FromBase64String(sent.Text("content.1.data")!));
    }

    [Fact]
    public async Task ASnapshotIsListedUnderTheNameItWasSavedAs()
    {
        await using var app = await WithMachineAsync();
        Show(app, Jpeg);

        var saved = (await app.AiOk("save_snapshot", new { machine = Address })).Text("saved");
        var listed = Assert.Single((await app.AiOk("list_recordings")).Items("recordings"));

        Assert.Matches(@"^Shop_mill_\d{8}_\d{6}_\d{3}\.jpg$", saved);
        Assert.Equal((saved, "snapshot", "Shop mill"), (listed.Text("file"), listed.Text("kind"), listed.Text("machine")));
        Assert.Equal(Jpeg.Length, listed.Number("size_bytes"));
    }

    [Fact]
    public async Task ARecordingRunsOnceAndSaysWhenNothingCameOfIt()
    {
        await using var app = await WithMachineAsync();

        var first = await app.AiOk("start_recording", new { machine = Address });
        var second = await app.AiOk("start_recording", new { machine = Address });
        var camera = await app.AiOk("get_camera", new { machine = Address });
        var stopped = await app.AiOk("stop_recording", new { machine = Address });
        var again = await app.AiOk("stop_recording", new { machine = Address });

        Assert.True(first.Flag("started"));
        Assert.False(second.Flag("started"));
        Assert.Equal(first.Text("file"), second.Text("file"));
        Assert.Equal(first.Text("file"), camera.Text("recording.file"));
        Assert.True(camera.Flag("running")); // the camera came on with it
        Assert.True(stopped.Flag("stopped"));
        Assert.Null(stopped.At("saved")); // no picture came
        Assert.False(again.Flag("stopped"));
        await app.Ok("stop_camera", new { machine = Address });
    }

    [Fact]
    public async Task TheRecordingsAreListedNewestFirstWithoutThoseThatStillRun()
    {
        await using var app = McpTestApp.Start();
        Assert.Equal(0, (await app.AiOk("list_recordings")).Number("total")); // the folder does not exist yet

        Keep(app, "Shop_mill_20260102_101500.mp4", 7);
        Keep(app, "bracket_timelapse_20260103_090000.mp4");
        Keep(app, "Shop_mill_20260101_080000_123.jpg");
        Keep(app, "Shop_mill_20260104_080000.mp4.part");
        Keep(app, "notes.txt");
        var all = await app.AiOk("list_recordings");
        var one = await app.AiOk("list_recordings", new { limit = 1 });
        var videos = await app.AiOk("list_recordings", new { kind = "video" });

        Assert.Equal(["timelapse", "video", "snapshot"], all.Items("recordings").Select(r => r.Text("kind")));
        Assert.Equal("bracket", all.Text("recordings.0.program"));
        Assert.Null(all.At("recordings.0.machine")); // its file does not say
        Assert.Equal("Shop mill", all.Text("recordings.1.machine"));
        Assert.Equal(new DateTime(2026, 1, 2, 10, 15, 0, DateTimeKind.Local).ToUniversalTime(), all.At("recordings.1.taken")!.Value.GetDateTime());
        Assert.DoesNotContain(app.Temp.Root, all.ToString()); // no path of the disk
        Assert.Equal((3, 1), ((int)one.Number("total")!, one.Items("recordings").Count));
        Assert.Equal("Shop_mill_20260102_101500.mp4", Assert.Single(videos.Items("recordings")).Text("file"));
        Assert.Contains("one of video, timelapse, snapshot", await app.AiRefused("list_recordings", new { kind = "film" }));
    }

    [Fact]
    public async Task ARecordingOfTheMachineIsOnlyWorkedWithInAStateThatHasIt()
    {
        await using var app = await WithMachineAsync();

        Assert.Equal("idle", (await app.AiOk("get_machine_recording", new { machine = Address })).Text("state"));
        Assert.Contains("path of a recording", await app.AiRefused("open_machine_recording", new { machine = Address, path = " " }));
        Assert.Contains("No recording is playing", await app.AiRefused("pause_machine_recording", new { machine = Address }));
        Assert.Contains("No recording is paused", await app.AiRefused("resume_machine_recording", new { machine = Address }));
        Assert.Contains("No recording is open", await app.AiRefused("seek_machine_recording", new { machine = Address, position = 0.5 }));
        Assert.Equal("idle", (await app.AiOk("close_machine_recording", new { machine = Address })).Text("state"));
    }
}
