using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace TinkerCNC.MCP;

/// <summary>
/// The AI programs that are connected, and who each of them is as an <see cref="Actor"/>: the id stands for its MCP
/// session, the name is what it calls itself when it connects.
///
/// What a session said when it began is also kept in a file in the app's data folder. After TinkerCNC was started
/// again (or the server let a quiet session go) a client still uses its old session id: the server asks here, and the
/// session goes on as if nothing had happened. A session nobody knows gets the answer 404, and the client connects anew.
/// </summary>
public sealed class SessionClients(AppPaths paths, Presence presence) : ISessionMigrationHandler
{
    public const string FileName = "mcp-sessions.json";
    private const int Kept = 200;
    private const int NameLength = 40;
    private static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    private readonly object _gate = new();
    private readonly HashSet<string> _restored = new(StringComparer.Ordinal);
    private Dictionary<string, Known>? _known;

    /// <summary>Who calls: a session of its own for each client, or, for a client without one, its name.</summary>
    public static Actor ActorOf(string? sessionId, Implementation? client)
    {
        var name = NameOf(client);
        // The session id lets a program speak as this client, so only a mark made from it is shown to others.
        return new Actor("ai-" + Mark(sessionId ?? $"{client?.Name} {client?.Version}"), name, true);
    }

    /// <summary>Whether this AI's session began before the app was started and was taken up again.</summary>
    public bool WasRestored(string actorId)
    {
        lock (_gate) return _restored.Contains(actorId);
    }

    /// <summary>The client ended its session: it leaves, and its session is forgotten.</summary>
    public void Ended(string sessionId)
    {
        lock (_gate)
        {
            if (Load().Remove(sessionId)) Save();
        }
        presence.Leave(ActorOf(sessionId, null).Id);
    }

    public ValueTask OnSessionInitializedAsync(HttpContext context, string sessionId, InitializeRequestParams initializeParams, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var known = Load();
            known[sessionId] = new Known(DateTime.UtcNow, JsonSerializer.SerializeToElement(initializeParams, McpJsonUtilities.DefaultOptions));
            foreach (var old in known.OrderByDescending(k => k.Value.At).Skip(Kept).ToList()) known.Remove(old.Key);
            Save();
        }
        return default;
    }

    public ValueTask<InitializeRequestParams?> AllowSessionMigrationAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!Load().TryGetValue(sessionId, out var known)) return new((InitializeRequestParams?)null);
            _restored.Add(ActorOf(sessionId, null).Id);
            return new(known.Began.Deserialize<InitializeRequestParams>(McpJsonUtilities.DefaultOptions));
        }
    }

    private static string Mark(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..10];

    /// <summary>What the client calls itself, fit to be shown: "Claude Code", also when it only says "claude-code".</summary>
    public static string NameOf(Implementation? client)
    {
        var name = client?.Title is { } title && !string.IsNullOrWhiteSpace(title) ? title : Spoken(client?.Name ?? "");
        name = string.Join(' ', new string(name.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) return Actor.Assistant.Name;
        return name.Length > NameLength ? name[..NameLength].TrimEnd() + "…" : name;
    }

    // A name for programs ("claude-code") as people write it; one with capitals or blanks was written for people already.
    private static string Spoken(string name) => name.Any(c => char.IsUpper(c) || c == ' ')
        ? name
        : string.Join(' ', name.Split('-', '_').Where(w => w.Length > 0).Select(w =>
            Initials.Contains(w) ? w.ToUpperInvariant() : char.ToUpperInvariant(w[0]) + w[1..]));

    private static readonly HashSet<string> Initials = new(StringComparer.Ordinal) { "ai", "mcp", "ide", "cli" };

    // Inside the lock.
    private Dictionary<string, Known> Load()
    {
        if (_known is not null) return _known;
        try
        {
            var all = JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(PathOf(FileName)), Workspace.Json) ?? [];
            _known = all.Where(k => k.Value.At > DateTime.UtcNow - KeptFor).ToDictionary(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _known = []; // the first start, or a file that cannot be read: clients connect anew
        }
        return _known;
    }

    // Inside the lock. Without the file clients only have to connect anew after a restart, so a failure is no reason to refuse one now.
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(paths.DataDirectory);
            var next = PathOf(FileName + ".new");
            File.WriteAllText(next, JsonSerializer.Serialize(_known, Workspace.Json));
            File.Move(next, PathOf(FileName), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string PathOf(string file) => Path.Combine(paths.DataDirectory, file);

    private sealed record Known(DateTime At, JsonElement Began);
}
