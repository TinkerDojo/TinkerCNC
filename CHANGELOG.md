# Changelog

All notable changes to TinkerCNC are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.5.0] - 2026-12-29

### Added
- **An AI can work in TinkerCNC, and you watch it.** The app has an MCP server at `/mcp` of the dashboard's address
  (`http://localhost:5185/mcp`): a program that speaks MCP, an AI such as Claude, reads what the machines are
  doing, prepares setups, start options and the queue, loads programs, watches a job and stops things. **Settings →
  AI** shows the address, the line that connects Claude Code, and what an AI may do. [`docs/mcp.md`](docs/mcp.md)
  has the whole picture and the list of the 100 tools.
- **The steps that move a machine stay yours.** Everything that makes a machine move, cut, switch something on or
  forget an alarm (start, resume, the go, home, unlock, jog, go to, a console command, air, bed cleaning, answering
  a tool change, stopping the queue), and everything that is lost for good, waits for your click when an AI asks: a
  dialog in every open dashboard names who asks, the step, the machine and what will happen, with **Allow** and
  **Don't allow**. Before a start it says where the work origin goes, what is probed, the tools the program asks
  for, the area it cuts and the time. Without an answer in two minutes the step is not done, and with no dashboard
  open it is refused at once. Reading, preparing and stopping (hold, pause, stop, reset) an AI does on its own.
- **Working together.** A connected AI stands in the top bar with its name and what it is doing; its menu leads to
  the machine or setup it works at, and **Send away…** ends its work at once. One AI works at a time. With each
  answer it is told what you did meanwhile and what the machines reported; what it did at a machine is written
  into that machine's console with its name, and shows in every open dashboard at once.
- **The camera's picture for an AI**, so it can look at the work area before it proposes a move, and guides it
  reads before it works: working together, safety at the machine, running a job, setups and the queue, watching a
  job, and what to do when something goes wrong.

### Changed
- **A new logo.** The app's mark is an end mill plunged into a pocket, beige on the brand's orange, in place of the
  "T": in the window and its icon, the browser tab, the installers and the packages. It is also there as a vector,
  `build/icons/TinkerCNC.svg`.
- **Every button of the dashboard is a tool.** The dashboard changes nothing on a machine or in the app's data on
  its own any more: each action goes through the same tool an AI calls (`src/TinkerCNC.MCP`), so both can do the
  same things and what a step needs is checked in one place. The pages look and work as before.
- Only programs on the computer TinkerCNC runs on reach the MCP server, also when the dashboard is opened to the
  network; a web page is refused. A door for scripts (`POST /api/tools/<name>`), which act as you without a
  click, is closed unless `ScriptApi` opens it.
- Checks that only the buttons made (a button that was greyed out) are now made where the step is done, so they
  hold for an AI and for a second window too, and say why:
  - A jog is refused in every state in which the jog buttons are off, and while it would go nowhere.
  - **While the bed is being cleaned, the head is not jogged, sent to a position or homed, and no file is listed
    or loaded from the machine.** Between two of its sweeps the machine reports Idle, so these got through before.
  - A command typed into the console is one line without hidden characters, and short enough for one packet.
  - The air is not switched by hand while a program moves the head or the bed is being cleaned; a bed cleaning
    does not start during a file transfer.
  - The machine's files are not listed or loaded while a job runs: during a transfer the machine takes no hold.
  - The queue says why when there is nothing to start, to give the go to or to clear. An entry whose runs are done
    is no longer removed, kept or given more runs; only waiting entries move; a setup's file whose stored copy is
    missing is refused when it is queued, not when its turn comes.
  - A notification is answered once: a second answer to the same tool change is refused.
  - Only a machine that was added by address can be removed from the list.
- The leveling height field also marks a value above 50 mm; the start refused it already.
- Closing the page while it connects to a machine ends that attempt.

### Fixed
- **One machine's queue could change an entry of another machine's queue**, a running one too: entry numbers count
  over all machines and were not checked against the queue they were used in.
- Deleting a setup for good while a queue still named it failed with a database error and could leave the setup
  without its files' entries. It is refused in words now: take it out of the queue first.
- The snapshot button did nothing when the camera had no picture yet; it says so now.

## [0.4.1] - 2026-12-29

### Changed
- **Five looks instead of two themes.** The dashboard comes in five looks, each in light and dark: **Indigo** (the
  one it starts with), **Studio**, **Primer**, **Sage** and **Ember**, chosen under **Settings → Appearance**
  together with light, dark or as the system says. They replace the blue and beige themes of 0.4.0; a browser that
  had chosen light or dark keeps that. The choice is kept in a cookie, so a page is drawn in its colours from the
  start. What stands behind pictures and code (camera, 3D views, timeline, console, G-code) is dark in every look.
- **Real components.** Buttons, fields, menus, dialogs, tabs and switches are MudBlazor components now, shipped
  with the app; they behave the same everywhere, work from the keyboard and are large enough for a finger.
- **A frame around every page.** A top bar with the buttons of the machine's panels (Controls, Console, G-code),
  the bell and the settings; the list of pages at the left, which folds to icons; and the panels at the right,
  which stand beside the page in a wide window and lie over it in a narrow one. The bell and its notifications
  are on every page, not only on a machine's.
- **The settings are a dialog** over whatever page is open (Notifications, Appearance, Language, About); their old
  addresses still open them. The recordings moved from Settings → Time-lapse to the camera card (see below).
- **Machines page.** One card a machine with **Connect** and **Camera only**; the network search is a line under
  the title and says why when it cannot search; a filter appears from four machines on; a machine is added in a
  dialog, where "Query" is now **Check**; removing a machine added by address is in the card's menu.
- **A machine's page.** Camera and toolpath stand side by side at the same height. An alarm is a red notice at the
  top with Unlock and Reset in it, and a failed or lost connection says why in a notice of its own. The camera has
  its controls in a bar above the picture, and **Recordings** opens a list of what was recorded (recordings,
  snapshots, time-lapses of jobs) with a player and a download, and the player for a recording on the machine. The
  toolpath has a legend of the tool colours and its explanations behind a help button.
- **Controls panel.** Hold, Resume, Home, Unlock and Reset come first and stay in view while the panel scrolls;
  then Position, Jog, Go to, Machine view and Air. The console follows the newest line only while one is at its
  end, so that earlier lines can be read while the machine talks. The place a click on the machine view sends the tool
  to stays marked until the tool is there.
- **Job card.** Without a program it offers three sources (Setups, On the machine, This computer); the picker is a
  dialog with the same three as tabs. The setup and the program are one block, with **Save options** filled only
  while something changed and "Save to another setup…" in the block's menu. The start options are rows with their
  explanation beside the control; Z probe and leveling are switches whose fields appear when they are on. The
  start panel reads from top to bottom: whether it can start, the estimated time, what starting does, the
  commands, where to start from, **Start job**; on a narrow card Start stays in reach in a bar at the bottom.
- **A running job** shows the time left and when it ends, the progress with the line, then the tool, the next tool
  change with the tool's name, the feed override and the measured operations. Waiting for a tool change is one
  alert with **Confirm** in it. After a stop, resuming is one notice with what can be done.
- **Queue and setups.** The queue's rows show position, file, setup, state and runs, with the rest in a menu;
  clearing the queue is in the card's menu and asks once more. A setup's file has **Open** and **Queue** on its
  row and replacing and deleting in its menu.
- **Keyboard.** A button that gives way to another keeps the keyboard where it was (after **Stop** it is on
  **Confirm stop**), and Escape closes a panel that lies over the page.
- **Runs.** A number of runs outside 1 to 999 is refused with a message at its field; before, it was changed to
  the nearest allowed number without a word.
- **French.** The spaces before `:`, `;`, `?`, `!` and inside « » are no-break spaces, so a mark never starts a
  line of its own.

### Fixed
- With two machines connecting at the same time, the first one's Connect button became usable again while it was
  still connecting.
- An error while disconnecting, while starting a recording or while taking a snapshot was not shown.
- After a failed download of an update, every open window kept showing it as running.
- The recording clock started again at 00:00 after an hour.
- The mouse wheel over a camera picture that is not zoomed held the page instead of scrolling it.
- An operation picked on the timeline was not marked in the program's text and could open out of view.
- The buttons of the 3D views did nothing where the browser has no WebGL; they are switched off there.
- The time at the timeline's cursor could cover the labels at its ends.
- A number outside its limits was not marked at its field.
- "Listing…" stayed forever when the machine's files could not be listed, and the list showed the error of an
  earlier failed start.
- The file switcher showed another file than the loaded one after a file failed to load.
- An empty setup in the picker said that files could be added there.
- With deleted setups shown, the file counts and the search included deleted files.
- The runs field of a queue entry lost the cursor at every arrow key.
- Trying **New setup** again after one of its files failed found its own name taken.
- Pressing **Add** again after some files were refused queued the accepted ones twice.
- Asking one machine by its address took the first answer on the network, so with several machines switched on,
  adding a machine could show another machine's name.
- Going from one machine's page straight to another's kept what the first one's cards showed (an error, a
  confirmation that was open, typed values).

## [0.4.0] - 2026-12-25

### Changed
- **A new look, in a light and a dark theme.** The dashboard now wears the TinkerDojo colours. Light is blue on
  beige, with orange (and beige on it) for what matters now; dark is beige on blue only. Orange and blue are never
  put together: the navigation, the tool rail and what stands behind pictures and code are blue in both themes and
  carry beige. It follows the system's setting, and **Settings → Appearance** picks one for this browser. Shapes
  are flat (no shadows, glows or gradients), cards are rounder, buttons and small items are pills, and the
  typeface is Outfit, shipped with the app. Green, amber and red still say what state the machine is in; an alarm
  is a red area with white on it. The first tool's colour on the timeline and in the 3D view is now sand.
- **Setups are worked with as setups.** The Setups page is a list with one row per setup (name, notes, number of
  files, the options in a few words, last start, where it is loaded), sorted by last use or by name and searched by
  name, notes or file name. Each setup has a page of its own: its files with **Open** and **Queue** for the
  connected machine, **Queue all files** with a number of runs, replacing and deleting a file on its row, and every
  start option with its values in words. The "Manage" mode is gone, and creating, renaming and the notes are dialogs.
- **The Job card shows the setup a program runs with.** Above the program: the setup's name (a link to its page) and
  notes, whether the options on the card are the stored ones, **Save options** (only while they differ, and saying
  that it changes them for all the setup's files) and **Revert**. Arrows and a list go to the setup's other files:
  the next piece is one click, and the options stay as they are set. "Save" and "Save…" are now **Save options**
  and **Save to a setup…**.
- **The program picker goes setup first, then file**, and opens on the setup that is loaded. Setups are managed on
  their own pages, no longer inside the picker.
- **Saving a program to another setup leaves nothing half done.** The dialog asks whether the program runs with that
  setup's options or the setup takes the options as set; either way the card and the setup agree afterwards.
- Opening a file from a setup's page lands on the machine's Job card, not at the top of its page.

### Fixed
- **Changed options are no longer lost without a word.** Choosing a file of another setup replaced options that
  were changed and not saved; the dashboard now asks first (save them, load without saving, or stay). Another file
  of the same setup keeps them.
- **The queue's "Add…" dialog queued files that were not on screen.** Files ticked for one setup stayed ticked,
  unseen, after another setup was chosen, and were queued with it. Choosing another setup now starts the ticks anew.
- **A setup name that is taken is refused.** The form offered "Replace", which moved the other setup with all its
  files to the deleted ones.
- Dates in German, French and Italian read "gespeichert heute 17:00", not "gespeichert am heute 17:00".
- In a dialog, Escape and Tab keep working after the button that had the focus went away.
- **Long names stay inside their boxes.** A long file name ran out of the start panel's list of steps (its path on
  the machine has no place to break), and the same happened to long file, setup and machine names and to links in
  notes in toasts, dialogs, notifications, the setup pages, the queue's notices and the navigation, where some
  widened the whole page on a phone. They now break or end in an ellipsis.
- The Controls panel no longer cuts the machine coordinates, and its buttons fit in German; on a phone the
  navigation, long button labels and the queue's rows keep their place.
- A job paused before its first line read "Probing" beside a Resume button; it reads "Paused".
- The reconnect dialog showed "Rejoining" and "trying again" at once.
- Switched-off main buttons and option rows are readable, and the focus ring is visible on beige.
- **Choosing a later tool to start from no longer loses the options.** Starting from a later tool switches scan
  margin, Z probe and leveling off and keeps the work origin, for that one run. Going back to the whole file left
  them off, so a setup's probing and leveling were gone until the file was loaded again. They now come back, also
  when the next file of the setup is chosen. While a later tool is chosen, the setup no longer reads "Unsaved
  changes" because of it, and saving stores the whole run's options, not the switched-off ones; the options
  remembered for the machine are the whole run's too.
- **Add machine refuses what is not an address.** Text with spaces or other signs, or a port that is none, was
  added as a machine.
- **Further runs of a job started from a later tool, or resumed, probe again.** Raising × on such a job ran the
  whole file for the next piece with the work origin, Z probe and leveling switched off, as the first run had them.
  The entry now keeps the options of a whole run.
- **The Z probe point stays where it was set when the same program is chosen again.** "Run again", and "Resume at
  line" followed by "Start the whole file instead", moved it to the middle of the program without a word and
  dropped the setup. The program is its setup's file again, with the options as they were.
- **Saving to a setup while a later tool or a resume is chosen saves the whole file.** The copy that begins at the
  tool was saved, and the card and the queue then named that copy while the machine ran the whole original.
- **A setup's options no longer stay on the card for a program without a setup.** Opening a setup's file and then
  choosing a file from this computer or the machine left the setup's work origin, probing and leveling set, and the
  next start remembered them as the machine's. Such a program now gets the options last started on the machine.
- **The page no longer dies** ("An unhandled error has occurred") when the chosen program is forgotten or changed
  at an unlucky moment, also from another window, or when a dialog is closed before its script has loaded.
- **A job that ran to its end is no longer taken for one that ended early** when its last moves were shorter than
  the time between two status reports: that stopped the queue and offered a resume. Up to five seconds of cutting
  (as estimated) may go unseen at the end.
- **A machine that dropped the connection is no longer shown as running.** The Job card kept "Running" with a
  countdown and held the resume offer back until the next connection; the state badge kept the last state.
- **A queue entry no longer offers a retry for a job that finished.** When the connection came back and the machine
  was still running the entry's job, the entry stayed failed; it is the running one again and counts when the job
  has finished (the queue stays stopped). A failed entry whose piece is finished from the Job card (Resume at
  line, or a start from a later tool of its file) is that run, not a second job beside it.
- **Connecting while the machine is in alarm no longer leaves its travel limits unread** (and with them Start, Go
  to, the air and the job options blocked) until the next connection: they are read once the alarm is over.
- **An alarm without a message no longer shows the previous alarm's.** The banner (which was missing altogether
  for a first alarm without a message, and with it Unlock) and the queue say "no message".
- The queue's × field shows the number of runs that was taken, not what was typed and refused.
- A job without probing reads "Starting…" before its first line, not "Probing", and a tool change that waits for
  someone says so also then.
- Jog, Go to, click-to-move and the air are refused while a program plays also when the machine reports Idle in
  the middle of it (a dwell); a bed cleaning started then pauses the job first.

## [0.3.6] - 2026-12-12

### Fixed
- **A leveled job with upright arcs can be resumed.** CAM programs lead the tool into a cut along a small arc that
  stands upright (`G18` or `G19`, the ZX or YZ plane). The height map could be worked into arcs in the XY plane only,
  so one such arc anywhere after the resume line refused the whole resume. These arcs are now written as short
  straight pieces along the arc (within 0.001 mm of it), each raised by the map. The estimate and the drawn
  toolpath took such an arc for one in the XY plane; they follow its own plane now, in the direction the machine
  turns it (the firmware takes the ZX plane as X then Z and turns the other way round).

## [0.3.5] - 2026-12-12

### Changed
- **Stop queue resets the machine.** After the running job has ended, the machine is reset (Ctrl-X), unlocked (`$X`)
  and homed (`$H`), each step sent once the one before shows in the status, so nothing of the stopped job is left in
  it. A queue that only waits for a job it did not start is cancelled as before and the machine left alone. The
  simulator now locks itself in an alarm on a reset until it is unlocked, as the firmware does.

### Fixed
- **A leveled job keeps its height map when the machine is switched off and on again.** The map was stored with the
  stopped job, and thrown away again as soon as the machine connected: the last status of the connection that had
  dropped still said "playing", so for a moment a job seemed to start that was not started here and not leveled,
  and its end, at the same line, replaced what was kept. The resume then ran without any height map and said
  nothing of it, cutting too high or too deep by whatever the map held (half a millimetre on a bowed board). A
  status from a connection that dropped no longer counts once the machine connects again. A job found still running
  after the connection came back, or after the app was started again, keeps the map of the kept job when it is
  that program further on and the machine still follows a map.
- **A resume inside a run of arcs cuts arcs.** Programs name `G2` or `G3` once for a run of arcs, and the lines
  before a resume or a restart copy can leave the machine in `G0` or `G1` only: a copy that began on an arc without
  its own `G2`/`G3` had that arc, and the ones after it up to the next line with a motion word, cut as straight
  lines to their ends, at full depth and cutting feed. The first cutting move of a copy now gets the arc mode
  written out. A leveled resume always wrote it.

## [0.3.4] - 2026-12-12

### Added
- **A leveled job resumes on its height map**, also after a power cut, which makes the machine forget it. Once the
  program runs, TinkerCNC reads the map from the machine (`M375.1`) and keeps it with the job's resume point; the
  resume switches the machine's own map off (`M370`) and works the map into the rest of the program: moves are split
  only where the map needs it (at grid lines, across twisted cells; arcs into shorter arcs), and their ends raised as
  the machine would raise them, within 0.001 mm. The Current job card says when it does, and still
  warns when the map could not be read. The simulator makes up a height map when it levels and answers `M375.1`
  and `M370`. After a tool change or `G28` the rest is written without a height until the program names one (the
  machine stands at its clearance height then), and a line that can't be followed safely (a probe move, a drilling
  cycle, a cut where the tool's position is not known) refuses the resume instead of cutting beside the map.

- **A resume measures its tool again before going down** (`M491` after the tool change), on by default and
  switched on the resume card. This makes up for the machine homing a little differently after a power cut and for
  a tool that moved in the collet; once measured, a notification says how much the length changed against the
  stopped job's, and wants attention above 0.05 mm. The probe is never measured this way (it would become the new
  reference). The simulator reports a tool length offset and measures it on `M491` (`--measure-drift` sets by how
  much it changes), and puts in the tool of an `M6` in a played program.

### Fixed
- **A resume goes back into the cut as slowly as the program went down.** The copy took the tool down to where it
  had stopped at the feed in force there, which in the middle of a cut is the cutting feed, several times the feed
  the program enters the work at. The place is cut free, but only as exactly as the machine finds it again (homed
  anew, the tool measured anew, chips in the cut), and a thin tool breaks on the difference. The tool now comes
  down at the feed in force only to the height the program went down from, and from there at the slowest feed the
  program went down at with this tool.
- **A rapid rate is no longer taken for the cutting feed.** The machine keeps one rate for rapid moves and one for
  cutting moves: an `F` on a `G0` line sets the first only (firmware, Robot). The program's state was read with a
  single feed, so after `G0 Z5 F3000` a resume or a restart from a tool operation set the cutting feed to 3000 mm/min
  and every cut ran at it until the program named a feed again. Both rates are now followed apart and set again
  apart (`G0 F…`, `G1 F…`), a line that begins with `F` counts as a cutting move as on the machine, and the time
  estimate no longer takes such cuts for rapid ones.
- **A resume checks the tool's length, and that the machine's own height map is off.** The check of the Z zero
  could not see the tool length offset, which every height depends on: the snapshot now keeps the tool in the
  spindle and its offset, and a resume that does not measure the tool again but finds the same tool with another
  offset is refused with the difference. A leveled resume switches a map the machine still follows off (`M370`)
  before it starts and is refused when the machine keeps reporting one, since that map would correct every height
  twice.
- **A resume no longer sets the Z zero.** It restored the work origin with `G10 L2 P0 X Y Z`, and the `Z` word makes
  the machine forget the measured length of the tool in the spindle: the rest of the job would have been cut too
  deep or too high by that length whenever the Z zero had been measured with another tool (the probe). The machine
  keeps its Z zero, the tool and its length when switched off, so the resume now sets X and Y only and is refused
  when the machine's Z zero is no longer the job's.
- **Auto leveling covers arcs at the edge of the part.** The area sent to the machine was measured through the
  chords arcs are drawn with, so an arc could reach a few hundredths of a millimetre beyond it, where the machine
  corrects nothing: the height stepped back by the map's whole value over the top of such an arc. The area now
  holds every arc as it is cut and is written in thousandths that are never rounded inwards.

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
