using TinkerCNC.Web.Components.Shared;

namespace TinkerCNC.Web.Services;

/// <summary>Whether the dashboard is light or dark: as the system says, or always the one.</summary>
public enum LookMode
{
    System,
    Light,
    Dark,
}

/// <summary>
/// How the dashboard looks in one browser: which of the looks (<see cref="Look.All"/>), and light or dark. It is the
/// browser's choice, like the language: a phone in the workshop and the PC at the desk each keep their own. Kept in
/// a cookie, so the first page the server sends is already in it.
/// </summary>
public sealed record LookChoice(LookTheme Look, LookMode Mode)
{
    public const string CookieName = "TinkerCNC.Look";

    /// <summary>What a browser gets that has not chosen.</summary>
    public static LookChoice First { get; } = new(Components.Shared.Look.First, LookMode.System);

    /// <summary>As the cookie holds it: <c>sage.dark</c>.</summary>
    public string Kept => $"{Look.Id}.{Mode.ToString().ToLowerInvariant()}";

    /// <summary>The choice a cookie holds; whatever of it cannot be read is as in <see cref="First"/>.</summary>
    public static LookChoice Parse(string? kept)
    {
        var parts = (kept ?? "").Split('.', 2);
        var mode = parts.Length == 2 && Enum.TryParse<LookMode>(parts[1], ignoreCase: true, out var named) && Enum.IsDefined(named)
            ? named
            : LookMode.System;
        return new(Components.Shared.Look.Of(parts[0]), mode);
    }

    public static LookChoice For(HttpContext http) => Parse(http.Request.Cookies[CookieName]);
}

/// <summary>
/// The look of this browser tab (one instance per circuit): what was chosen, whether the system is dark, and the
/// news that either changed. The frame draws from it (MainLayout) and keeps a new choice in the browser; the
/// settings choose.
/// </summary>
public sealed class Appearance
{
    public LookChoice Choice { get; private set; } = LookChoice.First;

    /// <summary>Whether the browser's system is dark. Known once the page has been asked.</summary>
    public bool SystemDark { get; private set; }

    /// <summary>Dark when the choice says so, or leaves it to the system and the system says so.</summary>
    public bool Dark => Choice.Mode == LookMode.Dark || (Choice.Mode == LookMode.System && SystemDark);

    /// <summary>Raised when the look, the mode or the system's mode changed.</summary>
    public event Action? Changed;

    /// <summary>What the browser brought along when the tab opened.</summary>
    public void Use(LookChoice choice) => Choice = choice;

    /// <summary>Chooses a look, a mode, or both.</summary>
    public void Choose(LookTheme? look = null, LookMode? mode = null)
    {
        var chosen = new LookChoice(look ?? Choice.Look, mode ?? Choice.Mode);
        if (chosen == Choice) return;
        Choice = chosen;
        Changed?.Invoke();
    }

    /// <summary>The system turned dark or light, or says for the first time which it is.</summary>
    public void SeeSystem(bool dark)
    {
        if (SystemDark == dark) return;
        SystemDark = dark;
        Changed?.Invoke();
    }
}
