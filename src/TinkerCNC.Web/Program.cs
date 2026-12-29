using MudBlazor;
using Microsoft.AspNetCore.Components.Server.Circuits;
using MudBlazor.Services;
using TinkerCNC.Host;
using TinkerCNC.MCP;
using TinkerCNC.Web.Components;
using TinkerCNC.Web.Components.Setups;
using TinkerCNC.Web.Localization;
using TinkerCNC.Web.Services;

namespace TinkerCNC.Web;

public static class Program
{
    [STAThread] // the window's web view (WebView2) needs a single-threaded apartment on Windows
    public static void Main(string[] args)
    {
        DesktopApp.HandleInstallerHooks();
        var app = Build(args);
        AppShells.For(app).Run(app);
    }

    private static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(DesktopApp.Options(args));

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        // The dashboard's controls. A confirmation ("saved") shows at the bottom for a few seconds (Toasts); the
        // words the controls bring themselves come from the language files (ControlTexts).
        builder.Services.AddMudServices(config =>
        {
            config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomCenter;
            config.SnackbarConfiguration.VisibleStateDuration = (int)Toasts.Lifetime.TotalMilliseconds;
            config.SnackbarConfiguration.ShowTransitionDuration = 150;
            config.SnackbarConfiguration.HideTransitionDuration = 300;
            config.SnackbarConfiguration.MaxDisplayedSnackbars = Toasts.Most;
            config.SnackbarConfiguration.PreventDuplicates = false;
            config.SnackbarConfiguration.ShowCloseIcon = false;
            config.SnackbarConfiguration.SnackbarVariant = Variant.Filled;
        });
        builder.Services.AddLocalizationInterceptor<ControlTexts>();

        builder.Services.AddTinkerCNCHost();
        // The tools: an AI works through them at /mcp, and the dashboard does everything it changes through the same
        // ones (Dashboard). WindowCircuit says that the user is here while a dashboard is open.
        builder.Services.AddTinkerCncMcp();
        builder.Services.AddScoped<Dashboard>();
        builder.Services.AddScoped<CircuitHandler, WindowCircuit>();
        builder.Services.AddScoped<Appearance>();
        builder.Services.AddScoped<Frame>();
        builder.Services.AddScoped<UiPreferences>();
        builder.Services.AddScoped<Texts>();
        builder.Services.AddScoped<SystemNotifications>();
        builder.Services.AddScoped<Toasts>();
        builder.Services.AddSingleton<MachineTargets>();
        builder.Services.AddSingleton<AppUpdates>();
        builder.Services.AddSingleton<AppInfo>();
        builder.Services.AddSingleton<DesktopWindow>();
        builder.Services.AddHostedService<BrowserLauncher>();

        var app = builder.Build();
        app.Services.WireTinkerCncMcp();
        Dashboard.ClearUploads(app.Services.GetRequiredService<AppPaths>());

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
        }
        app.UseTinkerCncMcp();
        // The "not found" page is for people; a program that calls the tools gets the bare answer.
        app.UseWhen(
            context => !IsForPrograms(context.Request.Path),
            pages => pages.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
        // Routing after the line above, not before everything as it would be on its own: an address that leads
        // nowhere is run again as "/not-found", and only a routing that comes after that finds the page for it.
        app.UseRouting();
        app.UseAntiforgery();

        app.MapStaticAssets();
        app.MapMediaEndpoints();
        app.MapToolpathEndpoints();
        app.MapLegalEndpoints();
        app.MapDesktopEndpoints();
        app.MapLanguageEndpoints();
        app.MapTinkerCncMcp();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
        return app;
    }

    /// <summary>Paths that programs call, not pages a person opens.</summary>
    private static bool IsForPrograms(PathString path) =>
        path.StartsWithSegments(TinkerCncMcp.Path) || path.StartsWithSegments(TinkerCncMcp.ToolApi);
}
