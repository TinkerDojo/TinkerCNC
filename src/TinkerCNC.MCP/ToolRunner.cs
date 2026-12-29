using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TinkerCNC.MCP;

/// <summary>What a tool answered, and the error behind a refusal as the services raised it (null when there was none).</summary>
public sealed record ToolAnswer(CallToolResult Result, Exception? Error = null);

/// <summary>
/// Runs a tool by its name, without the MCP protocol around it. The dashboard works through it (and a script on this
/// computer at <c>/api/tools/{name}</c>), so the user can do exactly what an AI can do and nothing is built twice.
/// </summary>
public sealed class ToolRunner(IServiceProvider services)
{
    private static readonly Dictionary<string, (Type Type, MethodInfo Method)> Tools = Find();
    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>The names of all tools.</summary>
    public static IReadOnlyCollection<string> Names => Tools.Keys;

    /// <summary>Every tool with the method that does its work.</summary>
    public static IEnumerable<(string Name, MethodInfo Method, McpServerToolAttribute Tool)> All =>
        Tools.Select(t => (t.Key, t.Value.Method, t.Value.Method.GetCustomAttribute<McpServerToolAttribute>()!));

    /// <summary>
    /// Why a tool cannot be called with these arguments, in words the caller can act on; null when they fit (or
    /// there is no such tool). The same check for the window and for an AI: the MCP library alone would answer a
    /// missing or misspelled argument with "An error occurred", and leave out one it does not know without a word.
    /// </summary>
    public static string? Problem(string name, IEnumerable<KeyValuePair<string, JsonElement>>? arguments) =>
        Tools.TryGetValue(name, out var tool) ? Bind(name, tool.Method, arguments, default).Problem : null;

    /// <summary>Whether a tool's step is the user's (<see cref="UserStepAttribute"/>).</summary>
    public static bool IsUserStep(string name) =>
        Tools.TryGetValue(name, out var tool) && tool.Method.GetCustomAttribute<UserStepAttribute>() is not null;

    /// <param name="actor">Who calls: the user, for the dashboard and for a script on this computer.</param>
    public async Task<ToolAnswer> RunAsync(string name, JsonElement? arguments, Actor actor, CancellationToken stop = default)
    {
        if (!Tools.TryGetValue(name, out var tool)) return new(Workspace.Text($"There is no tool named {name}.", failed: true));
        var (values, problem) = Bind(name, tool.Method,
            arguments is { ValueKind: JsonValueKind.Object } args ? args.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, p.Value)) : null, stop);
        if (problem is not null) return new(Workspace.Text(problem, failed: true));

        var about = tool.Method.GetCustomAttribute<McpServerToolAttribute>()!;
        var asked = new SessionCall(name, about.Title ?? name, about.ReadOnly, IsUserStep(name), actor, stop);
        using var call = SessionCall.Begin(asked);
        var target = tool.Method.IsStatic ? null : ActivatorUtilities.CreateInstance(services, tool.Type);
        try
        {
            // Every tool answers through Workspace.Run (the tests hold them to it).
            var answer = await (Task<CallToolResult>)tool.Method.Invoke(target, values)!;
            return new(answer, asked.Error);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is NotAllowedException or ILocalizedException)
        {
            return new(Workspace.Text(Text.Of(ex.InnerException).ToString(), failed: true), ex.InnerException);
        }
        finally
        {
            if (target is IAsyncDisposable later) await later.DisposeAsync();
            else if (target is IDisposable now) now.Dispose();
        }
    }

    // The values for the method's parameters, or what is wrong with the arguments.
    private static (object?[] Values, string? Problem) Bind(
        string name, MethodInfo method, IEnumerable<KeyValuePair<string, JsonElement>>? arguments, CancellationToken stop)
    {
        var given = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, value) in arguments ?? []) given[key] = value;
        var parameters = method.GetParameters();
        var values = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (parameter.ParameterType == typeof(CancellationToken))
            {
                values[i] = stop;
            }
            else if (given.Remove(parameter.Name!, out var value) && value.ValueKind != JsonValueKind.Null)
            {
                try
                {
                    values[i] = value.Deserialize(parameter.ParameterType, Workspace.Json);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or FormatException)
                {
                    return (values, $"{name}: {parameter.Name} cannot be {Short(value)}; it is {Kind(parameter.ParameterType)}.");
                }
            }
            else if (parameter.HasDefaultValue)
            {
                values[i] = parameter.DefaultValue;
            }
            else if (Optional(parameter))
            {
                values[i] = null;
            }
            else
            {
                return (values, $"{name} needs {parameter.Name}. {Takes(parameters)}");
            }
        }
        return given.Count > 0
            ? (values, $"{name} has no parameter {string.Join(", ", given.Keys)}. {Takes(parameters)}")
            : (values, null);
    }

    private static string Takes(ParameterInfo[] parameters)
    {
        var known = parameters.Where(p => p.ParameterType != typeof(CancellationToken))
            .Select(p => p.HasDefaultValue || Optional(p) ? p.Name! : p.Name + " (needed)").ToList();
        return known.Count > 0 ? $"It takes: {string.Join(", ", known)}." : "It takes nothing.";
    }

    // What a parameter is, in a word a caller understands: the first that fits.
    private static readonly IReadOnlyList<(Func<Type, bool> Fits, Func<Type, string> Word)> Kinds =
    [
        (type => type == typeof(string), _ => "a text"),
        (type => type == typeof(bool), _ => "true or false"),
        (type => type.IsEnum, type => "one of " + string.Join(", ", Enum.GetNames(type).Select(n => JsonNamingPolicy.SnakeCaseLower.ConvertName(n)))),
        (type => type.IsPrimitive || type == typeof(decimal), _ => "a number"),
        (type => type.IsArray || (type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && !typeof(System.Collections.IDictionary).IsAssignableFrom(type)),
            _ => "a list"),
        (type => Fields(type).Count > 0, type => "an object that may have: " + string.Join(", ", Fields(type))),
        (_ => true, _ => "an object"),
    ];

    // What an object of the app's own may carry, as a caller writes it.
    private static List<string> Fields(Type type) => type.Assembly != typeof(ToolRunner).Assembly
        ? []
        : [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name))];

    private static string Kind(Type type)
    {
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        return Kinds.First(kind => kind.Fits(plain)).Word(plain);
    }

    private static bool Optional(ParameterInfo parameter) =>
        Nullable.GetUnderlyingType(parameter.ParameterType) is not null
        || (!parameter.ParameterType.IsValueType && Nullability.Create(parameter).WriteState == NullabilityState.Nullable);

    private static string Short(JsonElement value)
    {
        var text = value.GetRawText();
        return text.Length > 60 ? text[..60] + "…" : text;
    }

    private static Dictionary<string, (Type, MethodInfo)> Find()
    {
        var tools = new Dictionary<string, (Type, MethodInfo)>(StringComparer.Ordinal);
        foreach (var type in typeof(ToolRunner).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<McpServerToolAttribute>() is not { } tool) continue;
                var name = tool.Name ?? method.Name;
                if (!tools.TryAdd(name, (type, method))) throw new InvalidOperationException($"Two tools are named {name}.");
            }
        }
        return tools;
    }
}
