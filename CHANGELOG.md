# Changelog

All notable changes to TinkerCNC are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.3.3] - 2026-12-04

### Changed
- **Loading a program answers at once.** Reading and analysing a file (a setup's file, one from this computer or
  the machine, a run again, a start from a tool operation, a resume) now runs in the background: the row that was
  clicked shows a spinner, the Job card says which file is being read, and the dashboard stays live meanwhile. A
  large program used to freeze the page for seconds with nothing on the screen.
- **Actions confirm what they did.** A short note at the bottom of the window follows a load, a save to a setup,
  a new setup, saved details, added or replaced files, a deleted or restored setup and jobs added to the queue.
- Buttons show that they are working: connecting on the machine's page, reading files chosen in the browser.
- Files on the machine have a visible **Load** on each row, like the files of a setup.
- **Emptying the queue** takes a second click, like stopping it.
- The **Setups** page loads and queues: with a machine connected, every file has **Load** (the file and the
  setup's options become that machine's program, and its page opens) and **Queue** (one run at the end of its
  queue). With several machines connected, a list chooses which one.
- On narrow windows and phones, where the start panel sits below the options, a **start bar** stays at the bottom
  of the window with the state and the Start button.
- **Dialogs** keep the keyboard: the focus goes to the first field, stays inside the dialog while tabbing and
  returns to where it was on closing; Enter in a field presses Save, Create or Add.
- **Plain words** instead of protocol terms: the camera hint, the search for machines on the network, and
  transfers, which now show a percentage instead of packets and bytes. The toolpath card folds its explanations
  into "About this view".
- The **navigation** on the left collapses to a strip of icons and opens again with the button beside the logo; the
  browser remembers the choice. A connected machine shows as an icon with its state dot.
- The **camera** card no longer shows a frame rate; a chip appears only while the camera is connecting.
- **Dates** read as people say them: "today 21:27", "yesterday 08:15", otherwise day and month in the
  dashboard's language.

### Fixed
- The view buttons of the toolpath card and the tools of the Job card wrap instead of running out of their card;
  on a phone the navigation keeps clear of the tool rail.
- The 3D view no longer writes two messages over each other when the browser cannot show it.
- A failed queue entry keeps the operation chosen under **Retry from**: the choice jumped back with every status
  report. Its list of operations is read in the background, once per file, instead of holding up the page.
- **Resuming a stopped job** no longer leaves the machine standing over the piece with the spindle running. The
  copy waited for the spindle to come up with `G4 P4000`, meant as four seconds in milliseconds, but the machine
  reads `P` as seconds: over an hour. It now waits four seconds (`G4 P4`). Time estimates read a program's own
  dwells the same way.
- A **queued job** probes Z where its setup says. A probe point outside the file's cutting area (the work origin
  itself, a spot on the stock beside the path) was moved to the middle of that area for every job the queue
  started, so the second job of a queue probed somewhere else than the same setup did from the Job card, and took
  its Z zero from there.
- A job that probes Z, uses the XYZ probe block or levels no longer runs with the **height map of the job before**:
  the machine keeps the map of auto leveling until it is cleared, so a job without leveling after a leveled one was
  cut along the earlier piece's surface, and a Z zero probed inside the old map's area was off by the map's value
  there. Such a start now clears the map first (`M370`). A start that probes nothing keeps it.

## [0.3.2] - 2026-11-12

### Fixed
- **Go to**, **jogs** and **bed cleaning** move in millimetres also after an inch program: the machine keeps the
  units a program leaves behind, and a move typed in millimetres went 25.4 times as far.
- Codes with a decimal part (`G91.1`, `G92.1`, `G59.1`) are no longer taken for `G91`, `G92`, `G59`. A program
  with `G91.1` in its header made jobs **started from a tool operation** run the rest in incremental mode.
- A job **resumed after a stop** no longer goes down to a height it does not know: after a retract in machine
  coordinates (`G53`) the tool stays at the clearance height, and a line right after a `G53` move in X or Y is not
  resumed at all. The toolpath view breaks the path there.
- A job started from a tool operation changes to that operation's tool also when the program names the tool on a
  line of its own (`T4`, then `M6`).
- Starting a job makes the program's **work offset** (`G54`…`G59`) the active one first, so the work origin set
  from the bed corner or the head position, and the probing, apply to the offset the program cuts in.
- **Go to** in work coordinates is refused while the machine does not report its work position, instead of moving
  to the typed numbers as machine coordinates.
- A feed on the same line as `G20`/`G21` is read in the units that line sets (restarts and resumes restated it
  25.4 times off).
- A queued job with the **XYZ probe block** waits for the go with a small step up and back down, so the head stays
  where it was put above the block instead of rising to the clearance height before probing.
- Starting from a tool operation of a job with **auto leveling** says that the copy runs without the height map.
- Probing, scan margin and leveling of a **4-axis** program use its own work coordinates, not the toolpath as
  turned by the A axis.

## [0.3.1] - 2026-11-12

### Fixed
- A job **started from a tool operation** or **resumed after a stop** no longer runs its rapid moves at the cutting
  feed. The copy restated the feed on a rapid move (`G0 F300`), which the machine takes as the speed of every later
  rapid; the feed now goes on a `G1`, and the rapids keep the machine's own speed.

## [0.3.0] - 2026-11-10

### Added
- **Resume after a stop**: where a running job is gets stored per machine (every 30 s, and at once when it ends
  early). After an emergency stop, an alarm or the machine switched off, also after reopening the app, the Job card
  offers to resume at that line: the work origin is restored, the tool asked for and measured, the head brought back
  to that point, and the program goes on from there.
- The dashboard speaks **English, German, French and Italian**. It follows the browser's (or, in the app's window,
  the system's) language; **Settings → Language** picks another one for this browser.
- **System notifications** (Settings → Notifications): tool changes, alarms and queue news also appear as the
  system's own notifications, even while the dashboard is in the background; a click opens the machine.

### Changed
- The **toolpath** view shows the program in the machine: the machine around it and the toolpath at the work origin,
  where it really cuts. Two tabs: **Live** (what has been cut so far) and **Preview** (the whole toolpath once the job
  has run); a Machine button frames the whole machine.
- **Start** on the Job card (now **Current job**) starts the queue with that job as its first entry: its run count can
  be raised while it runs, and further runs and queued entries follow, each waiting for the go.
- Running a file from this computer, a setup or the queue again **no longer uploads it again** when the machine
  already has it: the MD5 the machine announces for that file is compared first, without transferring anything.
- Camera recordings and job time-lapses are **MP4 files** (H.264) that every player and browser opens, instead of
  raw JPEG streams. The encoder is part of TinkerCNC (no ffmpeg or other native codec is needed); recordings cut
  short by closing the app are completed at the next start. Older `.mjpeg` recordings stay where they are.
- A camera recording keeps **every fifth frame** (in real time), a fifth of the data of recording every frame. While
  it runs, its file's size in Windows Explorer grows with it.
- A job's time-lapse records **one frame every second** (it used to stretch the interval up to a minute for long
  jobs) and plays 30 times faster than the job.
- **Start queue** works while a job runs: the running job counts as the queue's first, and the queue goes on once it
  has finished (it used to require an Idle machine).

## [0.2.0] - 2026-11-07

### Added
- A **job queue** per machine: files run one after the other with a setup's options and repeat counts, from the
  setup's files or dropped for these runs only. Every queued job starts paused (a buffered `M600`) until the
  machine's button is held or Resume is pressed, so the piece can be swapped. A failed job stops the queue with a
  retry from the interrupted tool operation. The queue is stored and survives a restart.
- **Start from** a tool operation: a program can begin at any of its tool changes with a trimmed copy that restates
  the modal state; after a job ended early, the Job card offers to run it again from the operation it was in, also
  for jobs started on the machine itself.

### Changed
- The 3D views (toolpath and machine) are navigated like Autodesk Fusion: middle-drag pans, Shift + middle-drag
  orbits about the point under the cursor (constrained to the vertical axis, never past the poles), the wheel zooms
  towards the cursor; left-drag orbits as well, touch gestures stay.
- Job handling on the machine page is one **Job** card: it offers a program (saved, on the machine, or from this
  computer with drag and drop), sets it up with the options on the left and a step-by-step summary of what
  starting will do, the estimated time and the Start button on the right, and while the job runs shows the time
  left, progress, tool and next tool change with larger Pause, Resume and Stop controls.
- Saved programs became **setups**: a named set of start options with any number of G-code files (one setup, a
  file per piece). Existing saved programs are migrated to one setup with one file each. Setups are picked and
  managed in the program dialog and on the new **Setups** page; saving a program offers an existing setup (add the
  file, optionally the options) or a new one. The data folder keeps `programs/` for the files; the settings are
  `SetupFilesDirectory` and `QueuedFilesDirectory`.
- The time-lapse job option records a time-lapse from the camera here (one frame every few seconds, into the
  recordings folder) instead of switching on the machine's own time-lapse (`M951`).

## [0.1.0] - 2026-11-06

### Added
- First public release: machine discovery and manual machines, dashboard with positions, jog, go-to, console,
  air and bed cleaning, machine views (top, side, 3D), job start with work origin, probing, leveling, scan margin
  and job modes, saved programs, job tracking with tool timeline and measured operation times, notifications,
  live camera with recordings and snapshots, time-lapse playback, Windows and macOS installers with updates,
  a CLI and a full machine simulator.
- NuGet packages `TinkerCNC.Core` (library) and `TinkerCNC.Cli` (dotnet tool), and a container image for running
  the dashboard as a server on Linux (`linux/amd64`, `linux/arm64`).
