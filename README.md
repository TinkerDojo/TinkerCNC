<p align="center">
  <img src="build/icons/TinkerCNC.png" width="96" alt="TinkerCNC logo">
</p>

<h1 align="center">TinkerCNC</h1>

<p align="center">
  <b>Open-source desktop app and web dashboard for the Makera Z1 and Z1 Pro.</b>*<br>
  Set a job up once, start it with probing and leveling, queue the next pieces, and pick a stopped job up again,
  with the camera, the toolpath in 3D and the time of the next tool change on screen.<br>
  <b>With an MCP server built in:</b> an AI such as Claude works in the app beside you, and every step that moves
  the machine waits for your click.
</p>

<p align="center">
  <a href="https://github.com/TinkerDojo/TinkerCNC/actions/workflows/ci.yml"><img src="https://github.com/TinkerDojo/TinkerCNC/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/TinkerDojo/TinkerCNC/releases/latest"><img src="https://img.shields.io/github/v/release/tinkerdojo/tinkercnc?label=release" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-blue.svg" alt="License: Apache-2.0"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <a href="docs/mcp.md"><img src="https://img.shields.io/badge/MCP-server%20built%20in-7C3AED" alt="MCP server built in"></a>
  <img src="https://img.shields.io/badge/tested-Windows%20%2B%20Makera%20Z1-2ea44f" alt="Tested: Windows with a Makera Z1">
  <img src="https://img.shields.io/badge/untested-macOS%20%7C%20Linux%20%7C%20Docker-lightgrey" alt="Untested: macOS, Linux, Docker">
</p>

> \* TinkerCNC is an independent community project. It is not affiliated with, endorsed by or supported by
> Makera. "Makera" and "Z1" are trademarks of their owner and appear in this README only to say which machine
> TinkerCNC is made for. See [Compatibility](#compatibility) and [License and trademarks](#license-and-trademarks).

> [!WARNING]
> **You use TinkerCNC at your own risk.** It moves a machine tool. It comes as it is, without any warranty, and
> neither its author nor its contributors are liable for any damage or injury from using it: to the machine, to
> tools and workpieces, to anything around them, or to you. See [Safety and liability](#safety-and-liability).
>
> **Only the Windows app has been tested with a real machine, a Makera Z1.** That is the Windows installer and the
> portable Windows build. The macOS installer, running from source on macOS or Linux, the container image (Docker)
> and the Z1 Pro are untested. See [What is tested](#what-is-tested).

![TinkerCNC in 45 seconds, against the simulated machine: connect, start the camera, open a setup and one of its files on the machine, choose the work origin and save it to the setup, go on to the setup's next file, start the job and watch it in the 3D toolpath and on the tool timeline, queue two more files from the setup's page, open the controls, and switch to dark](docs/images/demo.gif)

<p align="center"><sub>Recorded against the bundled machine simulator, sped up. Every screen is the current dashboard.</sub></p>

## What it does

### Start a job and know what will happen

![The Job card with a setup's file loaded: the setup and its file, the tool timeline, work origin, Z probe, and the start panel listing what starting does](docs/images/job-setup.png)

Pick a program from a **setup**, from the machine's SD card or from this computer. Choose the work origin (keep it,
the bed corner, where the head is, or the XYZ probe block), the auto Z probe and its point, auto leveling, scan
margin, a time-lapse and the machine's own job modes. The panel on the right says, step by step, what pressing
**Start job** will do, with the exact commands one click away. Loading a large file shows what is being read
instead of freezing, and every save, load and queue is confirmed on screen.

### Work with an AI beside you

![An AI named Claude at work, against the simulated machine: it arrives and stands in the top bar, loads a setup's file into the Job card, changes the work origin and asks to start the job; the user allows it, the job runs, and the AI's mark offers to send it away](docs/images/ai-demo.gif)

TinkerCNC has an [MCP](https://modelcontextprotocol.io) server built in, so an AI such as Claude can work in the
app while you watch. Every button of the dashboard is one of its 100 tools, and the dashboard itself works through
them: an AI can do what you can do by hand, nothing more and nothing hidden.

- **On its own it reads, prepares and stops:** what the machines are doing, the console, the camera's picture;
  setups, start options, the queue, loading a program; hold, pause, stop and reset.
- **Every step that makes a machine move, cut or switch something on waits for your click**, and so does
  everything that is lost for good. The dashboard shows who asks, the step, the machine and what it will do. With
  no dashboard open, such a step is refused.
- **You see it work.** The AI stands in the top bar with what it is doing, what it does at a machine is written
  into that machine's console with its name, and **Send away** ends its work.

![An AI named Claude asks to start a job: the dialog names the machine and the program and lists what the start will do, with the buttons Don't allow and Allow](docs/images/ai-asks.png)

Only programs on the computer TinkerCNC runs on reach the server. Connecting Claude Code is one line, which
**Settings → AI** shows too; [`docs/mcp.md`](docs/mcp.md) has the rest.

```sh
claude mcp add --transport http tinkercnc http://localhost:5185/mcp
```

### Watch it run

![A running job: live camera, the toolpath in 3D inside the machine, remaining time, progress, the current tool and the time of the next tool change](docs/images/dashboard.png)

The toolpath is drawn in the machine where it really cuts: live, with what has been cut so far, or as a preview of
the whole job. The timeline has one bar per tool operation with estimated times, replaced by **measured** ones after
the first run, and the clock time of the next tool change. Manual tool changes and alarms arrive as notifications,
also as system notifications when no tab is open. A job started on the machine itself is picked up the same way.

### Run batches without walking back to the computer

![A setup's page: its files, each opened or queued on the connected machine, and its start options in words](docs/images/setups.png)

A setup keeps the start options once and any number of G-code files, one per piece. Open or queue them from the
setup's page, and go from one piece to the next on the machine's Job card. The **queue** runs them one after the
other; every job you start is its first entry, and each further one waits for the go at the machine's own button
(or **Resume** here) before anything moves, so the piece can be swapped. A job that fails stops the queue and can
be retried from the tool operation it was in.

### Pick up where it stopped

After an emergency stop, an alarm or a power cut, also after closing the app, a job can be resumed at the line it
had reached (work origin restored, the tool measured again, the head brought back above that point), or started
again from any tool operation.

### Control the machine

![The controls panel beside a running job, in dark: hold, resume, home, unlock and reset, positions, jog and go-to](docs/images/dashboard-controls.png)

Positions in work and machine coordinates, jog, go-to with travel checks (typed or clicked in the top view), hold,
resume, home, unlock and reset, a console with history, the spindle blower, and bed cleaning that pauses a running
job, sweeps and resumes it. The panels open from the top bar and stand beside the page in a wide window; the list
of pages on the left folds to icons when you want the room.

### And the rest

- **A Windows app, and more to try.** The Windows installer (with automatic updates) and the portable build are
  what is tested. A macOS installer, a container image for a Linux box or Raspberry Pi next to the machine, and
  `dotnet run` exist too, [untested](#what-is-tested). The dashboard can be opened from any browser, tablet or
  phone on your network.
- **Speaks your language.** English, German, French and Italian, following the browser or the system.
- **Five looks, light or dark.** Indigo, Studio, Primer, Sage and Ember, each in light and dark, following the
  system or chosen under Settings.
- **Camera.** Live picture shared by every viewer, snapshots, MP4 recordings, and a time-lapse of every job you ask
  for.
- **Familiar if you have used a G-code sender** such as UGS, Candle or bCNC: TinkerCNC plays that role for the Z1,
  with the machine-specific parts (framed protocol, probing automation, job modes, spindle blower, camera) built in.
- **Made to be hacked on.** A C# protocol library (also on NuGet), host services without any UI, a CLI, a full
  machine simulator and a test suite: everything can be developed and tested without hardware.

## What is tested

TinkerCNC is young and moves quickly; version numbers are 0.x for a reason. One person develops it and uses it on
one machine, so "tested" means exactly this:

| What | Status |
|---|---|
| **Windows installer** (`TinkerCNC-win-x64-Setup.exe`) with a **Makera Z1** | **Tested**: in everyday use on a real machine |
| **Windows portable build** (`TinkerCNC-win-x64-Portable.zip`) with a **Makera Z1** | **Tested** on a real machine |
| macOS installer (`.pkg`, Apple silicon and Intel) | **Untested.** Built by the release workflow, never run with a machine |
| From source with `dotnet run` (Windows, macOS, Linux) | **Untested with a real machine.** Used for development, against the simulator |
| Container image (Docker; `linux/amd64`, `linux/arm64`) | **Untested.** Built by the release workflow, never run with a machine |
| Makera Z1 Pro | **Untested.** Expected to work like the Z1 |

Take anything that is not in the table as untested too. CI builds the app and runs the test suite against the
bundled simulator on Windows, macOS and Linux, so the untested builds are expected to start. Whether they drive a
real machine correctly, nobody has checked yet. If you try one, please send a
[machine test report](../../issues/new?template=machine_report.yml) and say how you ran it; what works and what
does not are equally useful.

From the use on the Z1, with the Windows app:

- **In everyday use:** connecting, jogging, starting jobs with the Z probe and auto leveling, the queue with the go
  at the machine's button, restarts from a tool operation and resumes after a stop.
- **Fixed from that use in 0.3.3:** a queued job probes Z exactly where its setup says; the height map of an
  earlier leveled job is cleared before a start that measures the stock anew; a resumed job waits four seconds
  for the spindle instead of over an hour. The [changelog](CHANGELOG.md) has the details.
- **New in 0.3.4, from resumes that broke thin mills and cut at another height:** a leveled job resumes on its
  height map, the tool is measured again before it goes down, the Z zero and the tool's length are checked and no
  longer overwritten, and the tool goes back into the cut at the feed the program went down with, not at the
  cutting feed.
- **Fixed from that use in 0.3.5:** a leveled job keeps its height map when the machine is switched off and on
  again (the resume ran without it), a resume that begins inside a run of arcs cuts arcs instead of straight
  lines, and Stop queue leaves the machine reset, unlocked and homed.
- **Fixed from that use in 0.3.6:** a leveled job whose program takes the tool into the cut along upright arcs
  (`G18`, `G19`) can be resumed on its height map.
- **New in 0.4.0:** setups with a page each and their place on the Job card, a new look in a light and a dark
  theme, and a round of fixes to restarts, resumes, the queue and what the dashboard shows when the connection
  drops. The [changelog](CHANGELOG.md) has the details.
- **New in 0.4.1:** the dashboard in five looks, each light and dark, built from ready-made components, with a
  top bar for a machine's panels and the settings as a dialog, and a round of fixes. The
  [changelog](CHANGELOG.md) has the details.
- **New in 0.5.0:** an MCP server, so an AI such as Claude can work in the app beside you: it reads, prepares and
  stops on its own, and every step that moves the machine waits for your click. Every button of the dashboard is
  one of its tools. And a new logo. The [changelog](CHANGELOG.md) and [`docs/mcp.md`](docs/mcp.md) have the
  details.

It controls a machine tool, so read [Safety and liability](#safety-and-liability) before the first job.

## Features

| Area | What you get |
|---|---|
| Machines | Discovery on the network with online/busy state, machines added by address, one shared connection per machine for every browser tab |
| Control | Positions (X/Y/Z/A, work and machine), hold / resume / home / unlock / reset, jog, go-to with travel checks, console with history, an alarm notice with unlock and reset |
| Machine views | Top view (tool, work origin, bed corner, program area, target), side view, 3D view with the Z1's bed as a model; heights of the tool's tip with the tool length offset taken out |
| Toolpath | 3D toolpath coloured by tool, drawn in the machine at the work origin with the stock under it; Live (cut so far) and Preview (the whole job) |
| Air | The Z1's spindle blower on/off, and bed cleaning in 1–3 passes that pauses and resumes a running job |
| Start a job | Programs from this computer (drag and drop), the machine's SD card or a setup's files; work origin, XYZ probe block, auto Z probe, auto leveling, scan margin, job modes, time-lapse recording; a step-by-step summary and the commands before starting; an earlier job's height map cleared when the stock is measured anew |
| Setups | Named start options with notes and any number of G-code files; a searchable list and a page per setup to manage its files, read its options and open or queue files on a connected machine; on the Job card the setup with Save options and Revert, and its other files one click away; replacing files, soft delete and restore, run counts |
| Job queue | Files queued per machine with a setup's options and repeat counts; a job started on the Job card is the queue's first entry, its repeats can be raised while it runs; every further job waits for the go (the machine's button or Resume) before it moves; failures stop the queue with a retry from the interrupted tool operation; unchanged files are not uploaded again (MD5) |
| Restart and resume | Start from any tool operation; where a running job is gets stored per machine (every 30 s, and at once when it ends early), so after an E-stop, alarm or power cut it resumes at that line, also after reopening the app; a leveled job resumes on its height map, the tool is measured again and goes back into the cut at the program's own way-down feed |
| Running job | Running file detection (also for jobs started on the machine), download cache by MD5, per-line time estimate, progress and remaining time scaled by the feed override |
| Tool timeline | One bar per tool operation, probing segment, cursor, predicted tool-change times, measured times replacing estimates after the first run |
| Notifications | Manual tool changes to confirm (`M490.2`), alarms and the queue's go, collected server-side; optionally as the system's own notifications |
| Working with an AI | An MCP server at `/mcp` with a tool for every action of the dashboard, which works through the same tools; reading, preparing and stopping are an AI's own, every step that moves a machine or loses something for good waits for your click in the dashboard; the AI shown in the top bar with what it is doing, one at a time, sent away with one click; guides for the AI built in; answers only programs on the same computer |
| Feedback | Loading states instead of a frozen page, a short confirmation after every save, load and queue, a second click before anything is emptied or stopped, dialogs that work from the keyboard |
| Layout | A list of pages that folds to icons, panels (controls, console, G-code, notifications) that open from the top bar and stand beside the page in a wide window, settings in a dialog over any page, a start bar that stays in reach on tablets and phones |
| Appearance | Five looks (Indigo, Studio, Primer, Sage, Ember), each in light and dark, following the system or chosen under Settings; components and typeface are shipped with the app, nothing is loaded from the internet |
| Languages | English, German, French and Italian, from the browser's or system's language or chosen under Settings |
| Camera | Live MJPEG from the machine's camera, snapshots, MP4 recordings (H.264 encoded in-process, no ffmpeg), one-frame-a-second time-lapses of jobs that play 30× faster, time-lapse playback with seek |
| Desktop app | Own window (WebView2 on Windows; WebKit on macOS, untested), per-user install without admin rights, in-app updates via Velopack |
| Developer tools | `TinkerCNC.Core` library, `tinkercnc-cli`, machine simulator with camera and time-lapse, 539 tests |

The complete feature reference is in [`docs/features.md`](docs/features.md).

## Quick start

### Windows (tested)

Download `TinkerCNC-win-x64-Setup.exe` from the
[latest release](https://github.com/TinkerDojo/TinkerCNC/releases/latest) and run it. The app installs per user
without admin rights, opens in its own window and updates itself from later releases. Or take
`TinkerCNC-win-x64-Portable.zip`, unpack it anywhere and start `TinkerCNC.exe`: nothing is installed. The builds
are not signed, so Windows SmartScreen warns the first time ("More info", then "Run anyway").

### macOS (untested)

The same release has a `.pkg` for Apple silicon and one for Intel Macs. They are built automatically and have never
been run with a machine. macOS asks you to allow the unsigned app in System Settings
(see [`docs/releases.md`](docs/releases.md)).

### From source (untested with a real machine)

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then, on Windows, macOS or Linux:

```sh
git clone https://github.com/TinkerDojo/TinkerCNC.git
cd tinkercnc
dotnet run --project src/TinkerCNC.Web          # dashboard at http://localhost:5185
```

To reach the dashboard from other devices on your network, start it with `--urls http://0.0.0.0:5185`. It has no
login and can move the machine, so do that only on a network you trust.

### Container for a Linux server or Raspberry Pi (untested)

```sh
docker run -d --name tinkercnc --network host -v tinkercnc-data:/data ghcr.io/tinkerdojo/tinkercnc:latest
```

Images for `linux/amd64` and `linux/arm64` are published with every release; [`compose.yaml`](compose.yaml) holds
the same setup. They have never been run with a machine. Host networking lets the container hear the machines'
discovery broadcasts; with `-p 5185:5185` instead, add machines by address. The dashboard then serves the whole
network, and it has no login.

### Command line and library

```sh
dotnet tool install -g TinkerCNC.Cli       # tinkercnc-cli discover | query | connect | serial
dotnet add package TinkerCNC.Core          # the protocol library, for tools of your own
```

### Try it without a machine

```sh
dotnet run --project tools/TinkerCNC.Simulator -- --job     # a fake machine running a demo program
dotnet run --project src/TinkerCNC.Web                      # the dashboard finds it through discovery
```

![The machines page listing a discovered machine](docs/images/machines.png)

## Compatibility

TinkerCNC is built for the **Makera Z1 and Z1 Pro**. It speaks the machine's framed control protocol over Wi-Fi/LAN
(TCP port 2222, UDP discovery on 3333) and over USB serial, and its WebSocket camera protocol, following the
open-source firmware the Z1 shares its command set with and what the machine itself reports.

| Machine | Status |
|---|---|
| Makera Z1 | Developed against and used on it, with the Windows app: connecting, status, console, jog, the air output, jobs started with the Z probe and auto leveling, the queue, restarts and resumes. |
| Makera Z1 Pro | Expected to work like the Z1 (same firmware line and protocol); not yet tried on one. A [machine test report](../../issues/new?template=machine_report.yml) from a Z1 Pro would be very welcome. |

Which builds have been run with a machine is listed under [What is tested](#what-is-tested).

Not implemented yet: the native USB transport and compressed (`.lz`) uploads. Open points are listed in
[`docs/protocol.md`](docs/protocol.md#limitations-and-open-questions).

## Safety and liability

TinkerCNC controls a machine tool. A wrong origin, a wrong option or a bug can break a tool, ruin a workpiece,
damage the machine or hurt someone.

- Check every program, work origin and start option before you start a job. The dashboard says what starting will
  do; it cannot know whether that is right for what is on the bed.
- Keep the emergency stop within reach and stay with the machine while it runs, also when a queue or a resumed job
  moves it.
- Take the time estimates, the drawn toolpath and the machine views as aids. They can differ from what the machine
  does.
- Open the dashboard to your network only if you trust everyone on it: it has no login and can move the machine.
- An AI that works in the app through its [MCP server](docs/mcp.md) is asked to wait for your click before every
  step that moves the machine. That is a guard against its mistakes, not a lock and not an emergency stop: read
  what it asks for before you allow it, and do not leave it alone with a running machine.

**No warranty and no liability.** TinkerCNC is provided as it is, without warranty of any kind. You use it entirely
at your own risk. Neither the author nor the contributors are liable for any damage, loss or injury that comes from
using it or from not being able to use it, including damage to the machine, to tools, workpieces and other
property. The full terms are sections 7 and 8 of the [Apache License 2.0](LICENSE).

## How it is built

```
src/TinkerCNC.Core         protocol library: discovery, transports, packet framing, typed messages + visitors,
                           G-code analysis, video clients, storage (SQLite)
src/TinkerCNC.Host         machine services shared by every front end: sessions, jobs, notifications, camera
src/TinkerCNC.MCP          the MCP server: a tool for every action, who is acting, the steps that wait for the user
src/TinkerCNC.Web          Blazor Server dashboard, desktop window and updates; builds TinkerCNC.exe / TinkerCNC
src/TinkerCNC.Cli          tinkercnc-cli: discovery, query, interactive console over LAN or serial
tools/TinkerCNC.Simulator  a machine for development: discovery, control protocol, SD card, camera, time-lapse
tests/TinkerCNC.Tests      xUnit tests (protocol, jobs, motion, storage, host services)
build/                     installer scripts (Velopack) and the icon generator
```

Machine logic lives in `TinkerCNC.Host` and `TinkerCNC.Core`; the UI only renders and forwards. Every action is a
tool of `TinkerCNC.MCP`, and the dashboard calls the same tools an AI does. Sequences that must
outlive a browser tab (bed cleaning, job start, operation timing, notifications) run in the host services. Messages
are typed records dispatched through visitors, so adding a packet type never touches a `switch`.

- [`docs/development.md`](docs/development.md) — building, tests, simulator, CLI, using the library
- [`docs/protocol.md`](docs/protocol.md) — discovery, framing, file transfer, job start, probing, video
- [`docs/features.md`](docs/features.md) — what every panel does, data folder and settings
- [`docs/mcp.md`](docs/mcp.md) — working with an AI: connecting, what it may do, the tools
- [`docs/releases.md`](docs/releases.md) — installers, updates, signing, the release workflow
- [`CONTRIBUTING.md`](CONTRIBUTING.md) — how to contribute, coding rules

## Related projects

- [Carvera Community Controller](https://github.com/Carvera-Community/Carvera_Controller) — the community's
  controller for Makera's machines (Python, GPL-2.0), with initial Z1 support since version 2.2.0. TinkerCNC is a
  from-scratch .NET implementation that focuses on a browser dashboard, job timing and multi-device access; both
  can coexist on the same network.
- [CarveraFirmware](https://github.com/MakeraInc/CarveraFirmware) — Makera's open-source machine firmware (GPL-3.0, a
  [Smoothieware](https://github.com/Smoothieware/Smoothieware) branch), which the Z1 shares its command set with; the
  primary reference for the protocol notes in `docs/protocol.md`. TinkerCNC contains no code from it.

## Roadmap

Ideas rather than promises; pick one up if you like:

- test reports from macOS, Linux and container users, and from Z1 Pro owners
- the height map on screen: whether auto leveling is active, and a button to clear it
- native USB transport and compressed (`.lz`) uploads
- a login for the dashboard, so it can safely be opened to a whole network
- Linux desktop packaging (AppImage / Flatpak) next to the container image
- more machine views and probing wizards, and an MQTT / Home Assistant bridge

## Contributing

Issues, machine test reports and pull requests are welcome. Please read [`CONTRIBUTING.md`](CONTRIBUTING.md): it
explains the sign-off every commit needs (Developer Certificate of Origin) and the coding rules. Everything can be
developed and tested against the simulator; CI runs the tests on Windows, macOS and Linux.

## License and trademarks

Copyright 2026 TinkerDojo and the TinkerCNC contributors. Licensed under the
[Apache License 2.0](LICENSE); see [`NOTICE`](NOTICE) and [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) for
the components it includes.

"TinkerCNC" and "TinkerDojo" and the TinkerCNC logo are trademarks of TinkerDojo and are not covered by the license;
forks must use another name and logo ([`COPYRIGHT.md`](COPYRIGHT.md)). Other product names are trademarks of their
respective owners and are used only to identify the machines this software works with. TinkerCNC is not affiliated
with, endorsed by or supported by any machine manufacturer.
