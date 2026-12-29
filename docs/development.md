# Development

## Prerequisites

- The [.NET 10 SDK](https://dotnet.microsoft.com/download) (`global.json` pins the major version). Windows, macOS
  and Linux all work for building, testing and running the dashboard as a server; the desktop window needs
  Windows (WebView2) or macOS (WebKit).
- No machine: the simulator below speaks the whole protocol.

## Repository layout

| Path | Contents |
|---|---|
| `src/TinkerCNC.Core` | The protocol library (namespaces `TinkerCNC.*`): discovery, transports, packet framing, typed messages and visitors, file transfer, G-code analysis and time estimates, operation history, setups and the job queue, video clients. No UI, no hosting. |
| `src/TinkerCNC.Host` | Machine services shared by every front end: sessions, discovery service, job control and tracking, bed cleaning, camera and time-lapse feeds, MP4 recording, notifications, data paths, and who works in the app together (`Together/`: the user, one AI, the user's click). No UI and no HTTP. |
| `src/TinkerCNC.MCP` | The app's MCP server: every action of the dashboard as a tool, for an AI and for the dashboard itself, with the guides an AI reads. Tools are thin and call the host services; see [`mcp.md`](mcp.md). |
| `src/TinkerCNC.Web` | The Blazor Server dashboard, media and toolpath endpoints, the desktop window (Photino) and updates (Velopack). Builds `TinkerCNC.exe` / `TinkerCNC`. |
| `src/TinkerCNC.Cli` | `tinkercnc-cli`: discovery, query, interactive console over LAN or serial. |
| `tools/TinkerCNC.Simulator` | A fake machine: UDP discovery, the framed control protocol, an SD card, job playback, camera and time-lapse WebSockets. |
| `tests/TinkerCNC.Tests` | xUnit tests. |
| `build/` | Installer scripts (`pack-windows.ps1`, `pack-macos.sh`) and the icon generator. |
| `docs/` | This documentation. |

## Build, test, run

```sh
dotnet build TinkerCNC.slnx
dotnet test TinkerCNC.slnx
dotnet run --project src/TinkerCNC.Web                              # http://localhost:5185
dotnet run --project src/TinkerCNC.Web --urls http://0.0.0.0:5185   # reachable from other devices (no login!)
dotnet run --project src/TinkerCNC.Web -- --TinkerCNC:Window=true   # in the app's own window
```

`dotnet run` starts the dashboard in the Development environment (see `Properties/launchSettings.json`). To keep a
development data folder apart from your real one, set `TinkerCNC__DataDirectory=/some/folder` in the environment or
pass `--TinkerCNC:DataDirectory=…`. All settings are listed in [`features.md`](features.md#data-folder-and-settings).

## Simulator

```sh
dotnet run --project tools/TinkerCNC.Simulator -- [--name Simulator] [--ip 127.0.0.1] [--video-port 82]
```

- `--job` starts a demo program at startup (three tools, `;@MKR` metadata header), as if it had been started on the
  machine; the console command `play /sd/gcodes/demo_part.nc` starts it again.
- `--speed 10` sets the playback speed (reported as the feed override, so remaining times stay consistent).
- `--manual-tool-change` makes every `M6` wait in state `Tool` (status `T:active,0.000,target`) until `M490.2`
  arrives, like a machine without a tool changer.
- `--pause-lifts-z` lifts the head 5 mm after `suspend`, like a machine with an `after_suspend_gcode`.
- `--measure-drift 0.1` makes `M491` in a program measure the tool 0.1 mm longer than it was (the length offset in
  `T` starts at 0), like a machine that homed a little differently after a power cut.
- `--query-path-only` leaves the MD5 out of the running-file reply; `--legacy-line-counter` reports lines like
  firmware before 2026-08-04.
- The text command `alarm` triggers an alarm. A reset (Ctrl-X) locks the simulator in an alarm ("ALARM: Abort during
  cycle") until `$X`, as the firmware does.

It announces itself on UDP 3333 and speaks the framed protocol on TCP 2222. On the video port it serves both
WebSockets: the live view is a top view of the bed with the tool position, and the time-lapse is a generated
150-frame recording. It takes uploads, lists `/sd/gcodes` (`ls -s`), sets the work offset with `G10 L2`, and runs
`buffer`ed commands when a program starts: `M600` pauses (state `Pause`) until `resume`, `M495` asks for the probe
(with `--manual-tool-change`) and pretends to probe for 2 s, `M6 Tn` asks for that tool. Port 82 needs elevated rights on some systems; the dashboard expects the
camera on port 82, so use the default when you want to see the camera.

## CLI

Installed as a dotnet tool (`dotnet tool install -g TinkerCNC.Cli`, command `tinkercnc-cli`) or run from source:

```sh
dotnet run --project src/TinkerCNC.Cli -- discover 5             # listen for LAN announcements
dotnet run --project src/TinkerCNC.Cli -- query 192.168.1.42     # unicast QUERY
dotnet run --project src/TinkerCNC.Cli -- connect 192.168.1.42   # interactive console (TCP 2222)
dotnet run --project src/TinkerCNC.Cli -- connect-name Workshop_CNC_1234
dotnet run --project src/TinkerCNC.Cli -- serial COM5            # interactive console over USB serial
dotnet run --project src/TinkerCNC.Cli -- ports                  # list serial ports
```

In the interactive console, plain lines are sent as text commands; `/status`, `/watch`, `/raw`, `/hold`, `/resume`,
`/reset` and `/quit` are local.

## Using the library

```csharp
await using var machine = MachineConnection.ForAddress("192.168.1.42");   // port 2222 by default
machine.StatusReceived += s => Console.WriteLine(s);                       // <Idle|MPos:...|WPos:...>
machine.InfoReceived += Console.WriteLine;
machine.MessageReceived += m => m.Accept(myVisitor);                       // typed IMachineMessage + visitor
await machine.ConnectAsync();
await machine.SendCommandAsync("G0 X10 Y10");
await machine.SendRealtimeAsync(RealtimeCommand.FeedHold);
```

Higher-level pieces live in `TinkerCNC.Host`: `MachineSession` (one shared connection with log, travel limits, air
and bed cleaning), `JobControl` (start, pause, stop a program with all options), `JobTracker` (progress, timeline,
measured times), `NotificationCenter`, `CameraService`. `HostServices.AddTinkerCNCHost()` registers them.

## Architecture notes

- **Core → Host → Web.** Core knows the protocol and files, Host knows machines and jobs, Web renders. Nothing in a
  lower layer references a higher one.
- **Typed messages, visitors, no switch.** Every packet type is a `sealed record` implementing `IMachineMessage` or
  `IHostMessage`; consumers implement a visitor (or derive from `MachineMessageVisitor`) and override only what
  they handle. Discriminators map to types through dictionaries. See `CONTRIBUTING.md` for the full rules.
- **Sequences run server-side.** Bed cleaning, job start, operation timing and notifications are host services that
  keep going when the browser tab closes; components subscribe to `Changed` events and re-render.
- **Texts are translated where they are shown.** The dashboard speaks English, German, French and Italian. Host
  services are shared by every open dashboard, so they hand out `Text` values (key + arguments, see
  `TinkerCNC.Core/Localization`), never finished strings; each dashboard resolves them in its own language. See
  [Translations](#translations).
- **Storage.** One SQLite file (`tinkercnc.db`) with a single ordered migration list in `AppDatabase`; files are
  referenced by name relative to the data folder so the folder can move; deletions are soft.

## The dashboard's pages

The dashboard is built from [MudBlazor](https://mudblazor.com) components (buttons, fields, menus, dialogs, tabs,
drawers), shipped with the app like the typeface: nothing is loaded from the internet. A page says what it shows
and forwards actions; machine logic stays in Host and Core.

- **The frame** is `Components/Layout/MainLayout.razor`: the top bar, the list of pages (`NavList`), the place of
  the side panels at the right, the bell (`NotificationBell`), the settings as a dialog (`SettingsDialog` with its
  parts in `Layout/Settings`) and the toasts. A page brings its side panels along with `SidePanels` / `SidePanel`;
  the scoped `Frame` service says which one is open and asks for the settings. `wwwroot/js/frame.js` keeps what the
  browser remembers (the look, the folded list, the open panel).
- **Shared pieces** are in `Components/Shared`: `PageHead`, `Section` (a card with icon, title, pill and tools),
  `Dialog` (rendered while a page shows it: `@if (...) { <Dialog ...> }`), `BusyButton` and `BusyIcon`, `Pill`,
  `StateBadge`, `MoreMenu` with `MenuAction`, `Empty`. Use them before writing a new one, and a MudBlazor component
  before a hand-built control.
- **Looks.** `Components/Shared/Look.cs` defines the five looks, each with a light and a dark palette;
  `LookStyle.razor` hands the chosen one to MudBlazor and to the style sheets as variables, and `Appearance` keeps
  the browser's choice in a cookie. Colours in a style sheet or a script come from those variables
  (`var(--mud-palette-...)`, and the app's own in `wwwroot/app.css`), never as fixed values, so that every look
  and both modes work; `LookTests` checks the contrast of each look.
- **What stays dark** in every look (camera, 3D views, timeline, console, G-code) carries the class `on-dark` and
  uses the `--stage-*` variables.
- **Style sheets**: `wwwroot/app.css` holds what every page shares (variables, page, cards, sections, pills,
  states, dialogs); `wwwroot/css/` has one sheet per area (`frame`, `settings`, `machines`, `machine`, `controls`,
  `job`, `run`, `queue`, `setups`). Check a change in a light and a dark look and at a phone's width.

## Translations

Every word the dashboard shows lives in one JSON file per language: `en.json` (English, also the fallback),
`de.json`, `fr.json` and `it.json` in a project's `Localization` folder, embedded into its assembly. A file holds
categories of named texts; a key is the category, a dot and the name:

```json
{
  "$notes": { "Queue.Gate": "Shown while a queued job waits; {0} is the job" },
  "Queue": {
    "Finished.Title": "Queue finished",
    "Gate": "{0} waits for the go"
  }
}
```

`Queue.Finished.Title` is the text `Finished.Title` of the category `Queue`. `$notes` (in `en.json` only) holds hints
for translators and is not shown.

| Where | Files | Used as |
|---|---|---|
| Dashboard | `src/TinkerCNC.Web/Localization/*.json` (categories `Common`, `Layout`, `Pages`, `Shared`, `Machine`, `Job`, `Setups`) | `@T["Job.Queue.Title"]`, `@T["Category.Name", arg]`, `@T.Count("Category.Name", n)`, `@T.Html("Category.Name")`, `Texts.Of("Category.Name")` |
| Host services | `src/TinkerCNC.Host/Localization/*.json` | `HostTexts.Of("Queue.Finished.Title", args)`, `HostTexts.Count("Key", n)` |
| Core library | `src/TinkerCNC.Core/Localization/*.json` | `CoreTexts.Of("Transfer.Cancelled")` |
| Tools (MCP) | `src/TinkerCNC.MCP/Localization/*.json`: what a person reads of a tool (the step an AI asks for, its wording, what the AI is doing) | `McpTexts.Of("Ask.Home")` |

- `T` (the scoped `Texts` service, injected into every component) resolves keys and `Text` values (`@T[error]`) in
  the language of the browser tab; `TextCatalog` reads the language files. Placeholders are `{0}`, `{1}`… as in
  `string.Format`.
- Counted texts have two keys, `Key.One` and `Key.Other` (`{0}` is the count); French uses the singular for 0 too.
- Errors meant for people are `LocalizedException`/`LocalizedTimeoutException` (or implement
  `ILocalizedException`); their `Message` stays English for logs. Console log lines and logs are not translated.
- What an AI reads stays English: a tool's name, title and description, its answer, a refusal (the English text of
  the same `Text` the dashboard shows translated), and the guides.
- The language is the one chosen under **Settings → Language** (a cookie, `TinkerCNC.Language`, so the server renders
  even the first page in it), else the browser's (in the app's window: the system's), else English. Only the language
  changes: the current culture (number and date formats) stays the server's, so nothing that builds commands is
  affected.
- `TranslationTests` fail when a language misses a key, a translation has other placeholders than the English text,
  the code names a key that does not exist, or a key is no longer used. Keys must be written literally
  (`T["Category.Name"]`), so the test can find them.
- French texts have a no-break space (U+00A0) before `:`, `;`, `?` and `!` and inside « », so that a line never
  begins with the mark (the tests check it); the dashboard's texts have one on both sides of `×` ("5 × 5") too.
- A new language: add it to `UiLanguages.All` and add a translated `<code>.json` next to every `en.json` (the tests
  list what is missing once it is in `TranslationTests.Languages`).

## Tools (MCP)

Everything the dashboard changes goes through a tool of `src/TinkerCNC.MCP`; [`mcp.md`](mcp.md) has the rules for a
tool and the list. To try tools while developing:

```sh
dotnet run --project src/TinkerCNC.Web -- --TinkerCNC:ScriptApi=true     # opens the door for scripts (acts as the user)
curl -X POST http://localhost:5185/api/tools/list_machines
curl -X POST http://localhost:5185/api/tools/connect_machine -d '{"machine":"127.0.0.1:2222"}'
claude mcp add --transport http tinkercnc http://localhost:5185/mcp       # as an AI: the user's steps ask in the dashboard
```

In the tests, `McpTestApp.Start()` gives the app's services and tools with the data in a temp folder and no machine:
`Ok` and `Refused` call a tool as the user, `AiOk` and `AiRefused` as an AI, `OpenDashboard(answer)` opens a
dashboard that allows or declines an AI's question, `ConnectAsync` is a client of the MCP server over HTTP.
`McpToolRuleTests` holds every tool to the rules (names, descriptions, read-only and destructive hints, whose step it
is), and `McpDocsTests` fails when `docs/mcp.md` does not list a tool, and says the row to add.

## Headless UI check

The dashboard can be driven with Playwright (Chromium) against the simulator for screenshots and smoke tests: start
the simulator with `--job`, start the dashboard, open `/`, click **Connect** on the simulated machine, and wait for
the state badge to show `Run`. The screenshots and the demo GIFs in `docs/images` were made in a headless browser
against the simulator at `--speed 2` (a GIF from single pictures, with a drawn pointer, put together with ffmpeg;
in the one of an AI at work, a small MCP client calls the tools between the pictures).
