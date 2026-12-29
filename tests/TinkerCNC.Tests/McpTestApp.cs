using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Protocol;
using TinkerCNC.Host;
using TinkerCNC.Host.Together;
using TinkerCNC.MCP;

namespace TinkerCNC.Tests;

/// <summary>
/// The app's services and tools as the app itself sets them up, with the data in a temp folder and without what runs
/// in the background (the search for machines on the network). Tools are called by name, as the dashboard calls them;
/// <see cref="ListenAsync"/> also serves them over HTTP on a free port of this computer, as a program meets them.
/// </summary>
public sealed class McpTestApp : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly List<IDisposable> _open = [];
    private HttpClient? _http;

    private McpTestApp(WebApplication app, TempDataFolder temp)
    {
        _app = app;
        Temp = temp;
    }

    /// <param name="scripts">Whether the door for scripts on this computer is open, as its setting opens it.</param>
    public static McpTestApp Start(Action<IServiceCollection>? configure = null, bool scripts = true)
    {
        var temp = new TempDataFolder();
        var builder = WebApplication.CreateBuilder(
            ["--environment=Development", $"--TinkerCNC:DataDirectory={temp.Root}", $"--{TinkerCncMcp.ScriptApiSetting}={scripts}"]);
        builder.Services.AddTinkerCNCHost();
        builder.Services.RemoveAll<IHostedService>(); // no search on the network, nothing that runs beside the test
        builder.Services.AddTinkerCncMcp();
        configure?.Invoke(builder.Services);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Services.WireTinkerCncMcp();
        app.UseTinkerCncMcp();
        app.MapTinkerCncMcp();
        return new McpTestApp(app, temp);
    }

    /// <summary>An AI as the tests name it.</summary>
    public static Actor Ai { get; } = new("ai-test", "Claude", true);

    public TempDataFolder Temp { get; }

    public T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    /// <summary>Calls a tool by its name with its parameters as an object with the tool's own (snake_case) names; as the user unless told otherwise.</summary>
    public Task<ToolAnswer> Call(string tool, object? arguments = null, Actor? actor = null) =>
        Get<ToolRunner>().RunAsync(tool, arguments is null ? null : JsonSerializer.SerializeToElement(arguments, Workspace.Json), actor ?? Actor.User);

    /// <summary>Calls a tool that must succeed; returns its JSON answer.</summary>
    public async Task<JsonElement> Ok(string tool, object? arguments = null, Actor? actor = null)
    {
        var answer = (await Call(tool, arguments, actor)).Result;
        var text = Workspace.TextOf(answer);
        Assert.False(answer.IsError == true, $"{tool} was refused: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Calls a tool that must refuse; returns the reason it gives.</summary>
    public async Task<string> Refused(string tool, object? arguments = null, Actor? actor = null)
    {
        var answer = (await Call(tool, arguments, actor)).Result;
        var text = Workspace.TextOf(answer);
        Assert.True(answer.IsError == true, $"{tool} should have refused but answered: {text}");
        return text;
    }

    /// <summary>The same two for the AI.</summary>
    public Task<JsonElement> AiOk(string tool, object? arguments = null) => Ok(tool, arguments, Ai);

    public Task<string> AiRefused(string tool, object? arguments = null) => Refused(tool, arguments, Ai);

    /// <summary>
    /// A dashboard is open from now on. With <paramref name="answer"/> somebody also sits at it: every question an
    /// AI's step asks is allowed (true) or declined (false) at once.
    /// </summary>
    public void OpenDashboard(bool? answer = null)
    {
        _open.Add(Get<Presence>().Window());
        if (answer is not { } allow) return;
        var approvals = Get<Approvals>();
        approvals.Changed += () =>
        {
            foreach (var open in approvals.Open) approvals.Answer(open.Id, allow);
        };
    }

    /// <summary>Every dashboard is closed.</summary>
    public void CloseDashboards()
    {
        foreach (var window in _open) window.Dispose();
        _open.Clear();
    }

    /// <summary>Serves the tools over HTTP; returns a client for the app's address.</summary>
    public async Task<HttpClient> ListenAsync()
    {
        if (_http is not null) return _http;
        await _app.StartAsync();
        return _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    /// <summary>Connects as a client of the protocol does: initialize, then "initialized".</summary>
    public async Task<Client> ConnectAsync(string name, string? title = null)
    {
        var http = await ListenAsync();
        var client = new Client(http, "");
        using var answer = await http.SendAsync(client.Request(HttpMethod.Post, new
        {
            jsonrpc = "2.0", id = 1, method = "initialize",
            @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name, title = title ?? "", version = "1.0" } },
        }));
        answer.EnsureSuccessStatusCode();
        client = client with { Session = answer.Headers.GetValues("Mcp-Session-Id").Single(), Greeting = await answer.Content.ReadAsStringAsync() };
        using var ready = await http.SendAsync(client.Request(HttpMethod.Post, new { jsonrpc = "2.0", method = "notifications/initialized" }));
        ready.EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Calls a tool through the door for scripts on this computer.</summary>
    public async Task<(HttpStatusCode Status, string Text)> ScriptCallAsync(string tool, object? arguments = null, string? origin = null)
    {
        var http = await ListenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{TinkerCncMcp.ToolApi}/{tool}");
        if (arguments is not null) request.Content = new StringContent(JsonSerializer.Serialize(arguments), Encoding.UTF8, "application/json");
        if (origin is not null) request.Headers.Add("Origin", origin);
        using var answer = await http.SendAsync(request);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        CloseDashboards();
        _http?.Dispose();
        await _app.DisposeAsync();
        Temp.Dispose();
    }

    /// <param name="Text">The tool's own answer.</param>
    /// <param name="News">What was put behind it; null when nothing was.</param>
    public sealed record Answer(bool IsError, string Text, string? News);

    /// <summary>A program that speaks MCP with the app.</summary>
    public sealed record Client(HttpClient Http, string Session, string Greeting = "")
    {
        public HttpRequestMessage Request(HttpMethod method, object? body)
        {
            var request = new HttpRequestMessage(method, TinkerCncMcp.Path);
            request.Headers.Add("Accept", "application/json, text/event-stream");
            if (Session.Length > 0)
            {
                request.Headers.Add("Mcp-Session-Id", Session);
                request.Headers.Add("MCP-Protocol-Version", "2025-06-18");
            }
            if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            return request;
        }

        /// <summary>The result of a request of the protocol, as JSON.</summary>
        public async Task<JsonElement> AskAsync(string method, object? parameters = null)
        {
            using var answer = await Http.SendAsync(Request(HttpMethod.Post, new { jsonrpc = "2.0", id = 3, method, @params = parameters ?? new { } }));
            var text = await answer.Content.ReadAsStringAsync();
            Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {text}");
            return Result(text);
        }

        public async Task<Answer> CallAsync(string tool, object? arguments = null)
        {
            var result = await AskAsync("tools/call", new { name = tool, arguments = arguments ?? new { } });
            var blocks = result.GetProperty("content").EnumerateArray().Select(b => b.GetProperty("text").GetString()!).ToList();
            return new Answer(result.TryGetProperty("isError", out var failed) && failed.GetBoolean(), blocks[0], blocks.ElementAtOrDefault(1));
        }

        /// <summary>Ends the session, as a client that is done does.</summary>
        public async Task<HttpStatusCode> EndAsync()
        {
            using var answer = await Http.SendAsync(Request(HttpMethod.Delete, null));
            return answer.StatusCode;
        }

        // The answer comes as one server-sent event, or as plain JSON.
        private static JsonElement Result(string text)
        {
            var data = text.Split('\n').FirstOrDefault(line => line.StartsWith("data: {", StringComparison.Ordinal))?[6..] ?? text;
            return JsonDocument.Parse(data).RootElement.GetProperty("result").Clone();
        }
    }
}

/// <summary>Short ways to read a tool's answer.</summary>
public static class AnswerReading
{
    /// <summary>The value at a path like <c>job.program.name</c> or <c>machines.0.address</c>; null when it is not there.</summary>
    public static JsonElement? At(this JsonElement answer, string path)
    {
        var at = answer;
        foreach (var name in path.Split('.'))
        {
            if (int.TryParse(name, out var index))
            {
                if (at.ValueKind != JsonValueKind.Array || index >= at.GetArrayLength()) return null;
                at = at[index];
            }
            else if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return null;
        }
        return at;
    }

    public static string? Text(this JsonElement answer, string path) => answer.At(path) is { } found ? found.ToString() : null;

    public static double? Number(this JsonElement answer, string path) =>
        answer.At(path) is { ValueKind: JsonValueKind.Number } found ? found.GetDouble() : null;

    public static bool? Flag(this JsonElement answer, string path) =>
        answer.At(path) is { ValueKind: JsonValueKind.True or JsonValueKind.False } found ? found.GetBoolean() : null;

    public static List<JsonElement> Items(this JsonElement answer, string path) =>
        answer.At(path) is { ValueKind: JsonValueKind.Array } found ? [.. found.EnumerateArray()] : [];
}
