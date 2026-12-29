using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TinkerCNC.MCP;

/// <summary>
/// The app's MCP server: an AI such as Claude works in TinkerCNC through it, at <c>/mcp</c> of the app's own
/// address (http://localhost:5185/mcp). Everything the dashboard can do is a tool here, and the dashboard itself
/// works through the same tools (<see cref="ToolRunner"/>).
///
/// A tool is a public method with <c>[McpServerTool]</c> on a class with <c>[McpServerToolType]</c> in this project;
/// it is found by itself. docs/mcp.md has the rules for writing one.
/// </summary>
public static class TinkerCncMcp
{
    public const string Path = "/mcp";
    public const string ToolApi = "/api/tools";

    /// <summary>
    /// The setting that opens <see cref="ToolApi"/>. It is closed unless asked for: whoever calls there acts as the
    /// user, so a step that would wait for the user's click when an AI asks is done at once.
    /// </summary>
    public const string ScriptApiSetting = "TinkerCNC:ScriptApi";

    /// <summary>What every client is told about this server when it connects.</summary>
    public const string Instructions =
        """
        TinkerCNC is the dashboard of desktop CNC machines: it finds them on the network, shows what they are doing,
        loads G-code programs, starts, pauses and stops jobs, keeps setups (programs with the options they start with)
        and a queue of jobs for each machine, and records the camera. You work in the same app the user sees, at the
        same time: what you do shows in their dashboard at once.

        Start with get_briefing: the machines and what each is doing, the loaded program, the queue, the setups, what
        the machines reported, who is here. Then read the guide for what you are asked to do (list_guides, get_guide).

        A machine is real. It cuts with a spinning tool, and what it has cut stays cut:
        - You may read everything, prepare a job (setups, start options, the queue, loading a program) and stop things
          (hold_machine, pause_job, stop_job, reset_machine).
        - Every step that makes a machine move, cut, switch something on or forget an alarm is the user's, and so is
          what is lost for good: the tool waits up to two minutes for their click in the dashboard and is refused when
          no dashboard is open. Tell the user that you are waiting and what for. A tool's description says when it is
          such a step.
        - Never work around a refusal: not with another tool, not with send_command. A step the user declined stays
          undone until they ask for it.
        - You are not at the machine. get_camera_picture shows its work area when the camera is on, and no more than
          that. Whether the material is clamped, the right tool is in the spindle and nothing lies in the way is the
          user's to check; say what you checked yourself (the program's size against the machine's travel, the tools
          it asks for, the options, the picture) and what you could not.

        Words: a machine is named by its address (192.168.1.50:2222) or its name. A program is a G-code file; the job
        is a program running on a machine. A setup is a named set of programs with the options they start with. The
        queue of a machine holds jobs that run one after another; each waits for the user's go at the machine.
        Lengths are millimetres, feeds millimetres a minute, times seconds; lines of a program count from 1.

        Working together:
        - An answer may end with "Since your last call": what the user did meanwhile and what the machines reported.
          Take it into account; what the user did stands.
        - Do not guess what the user wants where a wrong guess costs material: ask them.
        - Say what you are doing when it takes a while (set_activity).
        - One AI at a time. If you are told that another one is at work, tell the user and stop.
        """;

    /// <summary>The version of the app, as the server and get_status report it.</summary>
    public static string Version { get; } =
        typeof(TinkerCncMcp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    public static IServiceCollection AddTinkerCncMcp(this IServiceCollection services)
    {
        services.TryAddSingleton<IActorSource, CallActorSource>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Presence>();
        services.TryAddSingleton<Approvals>();
        services.AddSingleton<WorkLog>();
        services.AddSingleton<Workspace>();
        services.AddSingleton<GivenFiles>();
        services.AddSingleton<ToolRunner>();
        services.AddSingleton<SessionClients>();
        services.AddSingleton<ISessionMigrationHandler>(all => all.GetRequiredService<SessionClients>());
        services.AddSingleton<SessionNews>();
        services.AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = "tinkercnc",
                    Title = "TinkerCNC",
                    Version = Version,
                    Description = "Runs desktop CNC machines: programs, jobs, setups and queues; a person and an AI work in it together.",
                };
                options.ServerInstructions = Instructions;
            })
            // Each client has a session: that is how two AIs of the same make are told apart. SessionClients keeps the
            // sessions beyond a restart of the app.
            .WithHttpTransport(http => http.SessionMode = HttpServerSessionMode.Stateful)
            .WithToolsFromAssembly(typeof(TinkerCncMcp).Assembly, Workspace.Json)
            .WithPrompts(GuidePrompts.Prompts())
            .WithResources(GuidePrompts.Resources())
            .WithRequestFilters(filters => filters.AddCallToolFilter(AsCaller));
        return services;
    }

    // Around every tool call that comes through the MCP server: says who calls, and puts what the caller missed
    // behind the tool's answer. The dashboard's calls do not pass here, so their answers stay plain JSON.
    private static McpRequestHandler<CallToolRequestParams, CallToolResult> AsCaller(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, stop) =>
        {
            var services = context.Services ?? throw new InvalidOperationException("A tool call came without the app's services.");
            var actor = SessionClients.ActorOf(context.Server.SessionId, context.Server.ClientInfo);
            var tool = (context.MatchedPrimitive as McpServerTool)?.ProtocolTool;
            var name = context.Params?.Name ?? "";
            using var call = SessionCall.Begin(new SessionCall(name, tool?.Title ?? name, tool?.Annotations?.ReadOnlyHint == true, ToolRunner.IsUserStep(name), actor, stop));
            // An argument that is given as null counts as left out, as it does for the window (ToolRunner.Bind): the
            // library would try to make a number or a yes/no of it and answer with an error that says nothing.
            if (context.Params?.Arguments is { } given)
            {
                foreach (var empty in given.Where(a => a.Value.ValueKind == JsonValueKind.Null).Select(a => a.Key).ToList()) given.Remove(empty);
            }
            var answer = ToolRunner.Problem(name, context.Params?.Arguments) is { } unfit
                ? Workspace.Text(unfit, failed: true)
                : await next(context, stop);
            if (services.GetRequiredService<SessionNews>().For(actor) is { } news)
                answer.Content = [.. answer.Content, new TextContentBlock { Text = news }];
            return answer;
        };

    /// <summary>
    /// Keeps the server and the door for scripts to this computer; call it before the endpoints run. There is no
    /// login, and a tool can move a machine and reads files by path: so only programs on this computer are answered,
    /// also when the dashboard itself is opened to the network, and a web page that is open in a browser here (it
    /// would name itself as the sender) is refused.
    /// </summary>
    public static IApplicationBuilder UseTinkerCncMcp(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var path = context.Request.Path;
        var mine = path.StartsWithSegments(Path);
        if ((mine || path.StartsWithSegments(ToolApi)) && Refusal(context) is { } reason)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync(reason);
            return;
        }
        await next(context);
        // A client that is done says so by deleting its session; one that only vanishes loses its seat after a while.
        if (mine && HttpMethods.IsDelete(context.Request.Method) && context.Response.StatusCode < 300
            && context.Request.Headers["Mcp-Session-Id"].ToString() is { Length: > 0 } ended)
            context.RequestServices.GetRequiredService<SessionClients>().Ended(ended);
    });

    /// <summary>What happens between the people who are here is wired once, when the app starts.</summary>
    public static void WireTinkerCncMcp(this IServiceProvider services)
    {
        // What an AI asked the user is taken back when it leaves: nobody waits for the answer.
        services.GetRequiredService<Presence>().Left += services.GetRequiredService<Approvals>().Withdraw;
        services.GetRequiredService<WorkLog>(); // listens to what the machines report from the start
    }

    public static IEndpointRouteBuilder MapTinkerCncMcp(this IEndpointRouteBuilder app)
    {
        app.MapMcp(Path);
        if (!app.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>(ScriptApiSetting)) return app;

        // The door to the same tools for a script on this computer, as the user: the arguments as a JSON object in,
        // the tool's JSON answer out, or the reason as plain text with status 422 when the tool could not do it.
        // Only where the owner opened it: a machine moves here, and this door asks nobody.
        app.MapPost(ToolApi + "/{name}", async (string name, HttpContext context, ToolRunner runner) =>
        {
            JsonElement? arguments = null;
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync(context.RequestAborted);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    arguments = JsonSerializer.Deserialize<JsonElement>(body);
                }
                catch (JsonException)
                {
                    return Results.Text("The arguments are not valid JSON.", statusCode: StatusCodes.Status400BadRequest);
                }
            }
            var answer = (await runner.RunAsync(name, arguments, Actor.User, context.RequestAborted)).Result;
            var text = Workspace.TextOf(answer);
            return answer.IsError == true
                ? Results.Text(text, "text/plain; charset=utf-8", statusCode: StatusCodes.Status422UnprocessableEntity)
                : Results.Text(text, "application/json; charset=utf-8");
        });
        return app;
    }

    /// <summary>Whether an Origin header names a page served from this computer.</summary>
    public static bool IsLocalOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase));

    private static string? Refusal(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0 && !IsLocalOrigin(origin)) return "TinkerCNC's tools do not answer web pages.";
        if (context.Connection.RemoteIpAddress is { } sender && !IPAddress.IsLoopback(sender))
            return "TinkerCNC's tools only answer programs on the computer TinkerCNC runs on.";
        return null;
    }
}
