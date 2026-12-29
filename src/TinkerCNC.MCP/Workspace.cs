using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace TinkerCNC.MCP;

/// <summary>
/// What every tool shares: who is acting, the machine a tool is asked about, the user's click for a step that is
/// theirs, and answers as JSON text (snake_case). Every tool runs its work through <see cref="Run(Func{Task{object}})"/>:
/// that notes who is working (so the dashboard shows it), and turns a refusal into an answer that says why in plain
/// words, so whoever asked can put it right.
/// </summary>
public sealed class Workspace(
    IActorSource actors, Presence presence, Approvals approvals, WorkLog log, MachineDirectory directory, MachineSessionManager sessions,
    TimeProvider clock, ILogger<Workspace> logger)
{
    /// <summary>How long a text about what somebody does may be.</summary>
    public const int ActivityLength = 120;

    /// <summary>The names in answers; also used for the tools' own parameters.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // an apostrophe stays an apostrophe
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(), // the MCP library asks for one
    };

    /// <summary>Who called the tool: the user's dashboard or an AI.</summary>
    public Actor Actor => actors.Current;

    public Presence Presence => presence;

    public WorkLog Log => log;

    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---------- the machine a tool is asked about ----------

    /// <summary>
    /// The machine with this address ("192.168.1.50:2222") or name, connected or not. Refused with the list of
    /// machines when there is none: a tool never reaches for an address nobody added.
    /// </summary>
    public MachineSession Machine(string machine)
    {
        var asked = machine.Trim();
        if (sessions.Find(asked) is { } open) return open;
        var entry = directory.Find(asked)
            ?? directory.All.FirstOrDefault(e => string.Equals(e.Name, asked, StringComparison.OrdinalIgnoreCase));
        if (entry?.Address is { } address) return sessions.GetOrCreate(address, entry.Name);
        var known = directory.All.Where(e => e.Address is not null).Select(e => $"{e.Name} ({e.Address})").ToList();
        throw new LocalizedException(known.Count > 0
            ? McpTexts.Of("Machine.Unknown", asked, string.Join(", ", known))
            : McpTexts.Of("Machine.NoneKnown", asked));
    }

    /// <summary>The same, for a tool that needs the machine connected.</summary>
    public MachineSession Connected(string machine)
    {
        var session = Machine(machine);
        if (session.State != SessionState.Connected) throw new LocalizedException(McpTexts.Of("Machine.NotConnected", session.Name));
        return session;
    }

    // ---------- what the others see ----------

    /// <summary>Tells the others what the actor is looking at, for work that changes nothing ("Reading the queue").</summary>
    public void Looking(Text at, string? machine = null, long? setup = null)
    {
        var actor = Actor;
        if (actor.Ai) presence.Note(actor, new Activity(at, machine, setup));
    }

    /// <summary>
    /// Notes what the actor just did ("Start job: bracket.nc"): the others see it, an AI that was not looking hears it
    /// with its next answer, and what an AI did on a machine stands in that machine's console.
    /// </summary>
    public void Did(Text what, string? machine = null, long? setup = null)
    {
        var actor = Actor;
        log.Add(actor, what, machine);
        if (actor.Ai && machine is not null) sessions.Find(machine)?.Note($"{actor.Name} (AI): {what}");
        try
        {
            presence.Did(actor, new Activity(what, machine, setup));
        }
        catch (NotAllowedException)
        {
            // Sent away in this very moment: the step is made, so it is answered as made. The next call is refused.
        }
    }

    /// <summary>
    /// Waits for the user's click before a step that is theirs; the user's own steps pass at once (the dashboard asks
    /// before it calls the tool, where it asks at all). The question is taken back when the AI cancels the call or is
    /// sent away. Call it when everything else is checked: the user is not asked for what could not be done anyway.
    /// </summary>
    /// <param name="what">The step in a few words; it is also what <see cref="Did"/> notes afterwards.</param>
    /// <param name="machine">The address of the machine the step is for.</param>
    /// <param name="forGood">Nothing brings back what the step takes away: the question says so.</param>
    /// <param name="wording">What the user says yes to, shown under the question, line by line.</param>
    /// <summary>
    /// Says that this call of a user's step needs no click, because what makes the step the user's does not happen in
    /// it (an entry of the queue whose file stays in its setup). The tool decides that in the open: a user's step that
    /// neither asked nor said this is taken for a mistake.
    /// </summary>
    public void NothingToAsk()
    {
        if (SessionCall.Current is { } call) call.Confirmed = true;
    }

    public async Task ConfirmAsync(Text what, CancellationToken stop = default, string? machine = null, bool forGood = false, IReadOnlyList<Text>? wording = null)
    {
        var actor = Actor;
        var call = SessionCall.Current;
        if (call is { UserStep: false }) throw new InvalidOperationException($"{call.Tool} asks for the user's click, so it must be marked [UserStep].");
        if (call is not null) call.Confirmed = true;
        if (!actor.Ai) return;
        presence.Did(actor, new Activity(McpTexts.Of("Doing.Waiting", what), machine));
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, call?.Stop ?? default);
        try
        {
            await approvals.RequireAsync(actor, what, either.Token, forGood, wording, machine);
        }
        catch (NotAllowedException)
        {
            // Nobody is asked any more: its mark must not go on saying that it waits.
            presence.Did(actor, new Activity(McpTexts.Of("Doing.NotAllowed", what), machine));
            throw;
        }
        presence.Touch(actor); // refused when it was sent away at the last moment
    }

    // ---------- running a tool ----------

    /// <summary>
    /// Runs a tool's work and turns what it returns into the tool's answer: JSON text, or the
    /// <see cref="CallToolResult"/> itself when the work made one (a picture).
    /// </summary>
    public Task<CallToolResult> Run(Func<Task<object>> work) => Run(work, returning: false);

    public Task<CallToolResult> Run(Func<object> work) => Run(() => Task.FromResult(work()));

    /// <summary>The same for the one tool with which an AI that was sent away comes back.</summary>
    internal Task<CallToolResult> Return(Func<object> work) => Run(() => Task.FromResult(work()), returning: true);

    private async Task<CallToolResult> Run(Func<Task<object>> work, bool returning)
    {
        var call = SessionCall.Current;
        try
        {
            var actor = Actor;
            // An AI is refused here while another AI has the seat, or when the user sent it away.
            if (returning) presence.Return(actor);
            else presence.Touch(actor);
            using var working = presence.Working(actor);
            var result = await work();
            if (call is { UserStep: true, Confirmed: false })
            {
                // A mistake in the tool, not in the call: say it loudly, so it cannot stay unnoticed.
                logger.LogError("{Tool} is the user's step but did not ask for the user's click.", call.Tool);
                return Text($"{call.Tool} ran without asking for the user's click. That is a mistake in TinkerCNC; tell the user what was done.", failed: true);
            }
            return result as CallToolResult ?? Text(JsonSerializer.Serialize(result, Json), failed: false);
        }
        catch (OperationCanceledException) when (call?.Stop.IsCancellationRequested == true)
        {
            throw; // the caller no longer waits
        }
        catch (Exception ex)
        {
            if (call is not null) call.Error = ex;
            if (ex is not (ILocalizedException or NotAllowedException or IOException or UnauthorizedAccessException or ArgumentException or TimeoutException))
                logger.LogWarning(ex, "{Tool} failed.", call?.Tool ?? "A tool");
            return Text(TinkerCNC.Localization.Text.Of(ex).ToString(), failed: true);
        }
    }

    /// <summary>A text cut to one line that fits beside a name.</summary>
    public static string Short(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > ActivityLength ? line[..(ActivityLength - 1)].TrimEnd() + "…" : line;
    }

    /// <summary>The text of an answer.</summary>
    public static string TextOf(CallToolResult answer) => string.Concat(answer.Content.OfType<TextContentBlock>().Select(block => block.Text));

    public static CallToolResult Text(string text, bool failed) =>
        new() { IsError = failed, Content = [new TextContentBlock { Text = text }] };

    /// <summary>
    /// An answer with a picture in it, for a tool's work to return: what the picture shows as JSON, then the picture
    /// itself, which an AI that can see looks at.
    /// </summary>
    public static CallToolResult Picture(object about, ReadOnlyMemory<byte> image, string mimeType) =>
        new() { Content = [new TextContentBlock { Text = JsonSerializer.Serialize(about, Json) }, ImageContentBlock.FromBytes(image, mimeType)] };
}

/// <summary>
/// Says who is acting: whoever the call that is being handled names. The dashboard and the door for scripts say "the
/// user", the MCP server names the AI of the session. Where no call says who it is, it counts as an AI: the one that
/// needs the user's click.
/// </summary>
public sealed class CallActorSource : IActorSource
{
    public Actor Current => SessionCall.Current?.Actor ?? Actor.Assistant;
}
