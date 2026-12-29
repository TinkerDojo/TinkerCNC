using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Server.Circuits;
using TinkerCNC.Host;
using TinkerCNC.Host.Together;
using TinkerCNC.Localization;
using TinkerCNC.MCP;

namespace TinkerCNC.Web.Services;

/// <summary>
/// How one open dashboard changes anything: through the tools an AI uses (<see cref="ToolRunner"/>), as the user.
/// So the user can do nothing by hand that an AI cannot do, and the other way round; what a step needs is checked in
/// one place. The dashboard still reads what it shows from the machine services themselves.
///
/// A tool that cannot do it throws here what the services threw, so a part of the page shows the reason in its own
/// language and can still tell one kind of error from another.
/// </summary>
public sealed class Dashboard(ToolRunner runner, AppPaths paths) : IDisposable
{
    private readonly CancellationTokenSource _closed = new();

    /// <summary>
    /// Runs a tool as the user and returns its answer. Arguments carry the tool's own parameter names
    /// (<c>new { machine = Session.Address, passes = 2 }</c>); one that is null is left out. An object of the app
    /// that is given as an argument (start options) is written as the tools read it.
    /// </summary>
    public async Task<JsonElement> Call(string tool, object? arguments = null)
    {
        JsonElement? given = arguments is null ? null : JsonSerializer.SerializeToElement(arguments, Workspace.Json);
        var answer = await runner.RunAsync(tool, given, Actor.User, _closed.Token);
        if (answer.Error is { } error) ExceptionDispatchInfo.Capture(error).Throw();
        var text = Workspace.TextOf(answer.Result);
        // Only a call the tool does not know arrives here without an error of the services: a mistake in the page.
        if (answer.Result.IsError == true) throw new LocalizedException(Text.Plain(text));
        if (text.Length == 0) return default;
        using var read = JsonDocument.Parse(text);
        return read.RootElement.Clone();
    }

    /// <summary>
    /// Runs a tool that takes a file, with what the browser sent. A tool takes a file by its path on the computer the
    /// app runs on (an AI names one the same way), so the bytes are kept, exactly as they came, in a file of the app's
    /// data folder for the length of the call. <paramref name="arguments"/> gets that path.
    /// </summary>
    public async Task<JsonElement> CallWithFile(string tool, byte[] content, Func<string, object> arguments)
    {
        var folder = UploadFolder(paths);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(path, content, _closed.Token);
        try
        {
            return await Call(tool, arguments(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Where what a browser sent waits for its tool; emptied when the app starts, should a call have been cut off.</summary>
    public static string UploadFolder(AppPaths paths) => paths.Uploads;

    public static void ClearUploads(AppPaths paths)
    {
        var folder = UploadFolder(paths);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    /// <summary>Tells the others where this dashboard is looking. A courtesy: when it fails, nothing is said.</summary>
    public async Task Announce(string? machine = null, long? setup = null)
    {
        try
        {
            await Call("set_activity", new { machine, setup });
        }
        catch (Exception ex) when (ex is ILocalizedException or NotAllowedException or InvalidOperationException or OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
    }
}

/// <summary>
/// The user is here while a dashboard is open in a browser or in the app's window: an AI's question can then be
/// answered, and the top bar of every dashboard shows the user's mark.
/// </summary>
public sealed class WindowCircuit(Presence presence) : CircuitHandler, IDisposable
{
    private IDisposable? _here;

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _here ??= presence.Window();
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _here, null)?.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => Interlocked.Exchange(ref _here, null)?.Dispose();
}
