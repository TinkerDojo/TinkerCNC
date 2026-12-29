# Working with an AI (MCP)

TinkerCNC has an [MCP](https://modelcontextprotocol.io) server built in. A program that speaks MCP, an AI such as
Claude, works in the app through it: it reads what the machines are doing, prepares setups and jobs, and asks you
for the steps that move a machine. You watch it in the dashboard while it works.

The server is not an extra beside the dashboard: **every button of the dashboard is one of its tools**, and the
dashboard itself works through them. So an AI can do what you can do by hand, nothing more and nothing hidden, and
what a step needs is checked in one place.

## Connecting

The server is at `/mcp` of the dashboard's own address, `http://localhost:5185/mcp` unless you changed the port.
**Settings → AI** shows the address and the line for Claude Code:

```sh
claude mcp add --transport http tinkercnc http://localhost:5185/mcp
```

Any other client that speaks MCP over HTTP (streamable HTTP, with a session) takes the same address.

Only programs **on the computer TinkerCNC runs on** are answered, also when the dashboard itself is opened to the
network (`--urls http://0.0.0.0:5185`): a request from another computer, or from a web page, is refused. There is no
login, so this is what keeps the machine yours. For a TinkerCNC on another box (a container beside the machine, a
Raspberry Pi), bring its port to your computer first, for example `ssh -L 5185:localhost:5185 you@the-box`, and
connect to `http://localhost:5185/mcp`. A container must share the host's network (`--network host`, as
[`releases.md`](releases.md) starts it), so that a client on that host counts as local.

## What an AI may do, and what stays yours

A machine is real: it cuts with a spinning tool. The tools are split by one rule.

- **Reading** needs nobody: machines, state, positions, the console, the loaded program, the queue, setups, the
  camera's picture, recordings, notifications.
- **Preparing** an AI does on its own: setups and their files, start options, the queue's entries, loading a
  program into the job card, switching the camera on, a snapshot, a recording. None of this reaches a machine's
  motion before a start.
- **Stopping** an AI does on its own: hold, pause, stop the job, reset, air off. These move nothing. One case is
  left out: while the machine is held, stopping the job would let go of the hold, and the head could finish the move
  it was held in. An AI is refused that stop; it can reset the machine, or ask you with `stop_held_job`.
- **Every step that makes a machine move, cut, switch something on or forget an alarm waits for your click**, and so
  does everything that is lost for good. The dashboard shows who asks, the step, the machine and what it will do;
  **Allow** or **Don't allow**. Without an answer in two minutes the step is not done. When no dashboard is open,
  such a step is refused at once: nobody could see the question.

The steps that wait for your click:

<!-- user-steps:start -->
| Step | Tool |
|---|---|
| Disconnect from a machine | `disconnect_machine` |
| Let a held machine go on | `resume_machine` |
| Home a machine | `home_machine` |
| Clear a machine's alarm | `unlock_machine` |
| Jog the head | `jog_machine` |
| Move the head to a position | `move_machine` |
| Switch the air on | `start_air` |
| Clean the bed | `start_bed_cleaning` |
| End the bed cleaning early | `stop_bed_cleaning` |
| Send a command to a machine | `send_command` |
| Answer a notification | `answer_notification` |
| Dismiss a notification | `dismiss_notification` |
| Fetch the running program again | `refetch_program` |
| Start the job | `start_job` |
| Resume the job | `resume_job` |
| Stop a held job | `stop_held_job` |
| Forget the job that was cut off | `discard_lost_job` |
| Take an entry out of the queue | `remove_queue_entry` |
| Clear the queue | `clear_queue` |
| Start the queue | `start_queue` |
| Give the go to the queue's job | `resume_queue` |
| Stop the queue | `stop_queue` |
| Delete a setup for good | `delete_setup_forever` |
| Replace a setup's file | `replace_setup_file` |
| Delete a setup's file for good | `delete_setup_file_forever` |
<!-- user-steps:end -->

Some of these move nothing and are yours all the same:

- **Disconnecting** ends the watch over a running job, and a bed cleaning with it.
- **Fetching the running program again**: while the machine sends the file, it takes no hold and no stop from the
  app.
- **Ending a bed cleaning early** sends the head back to where it was, and a program that was paused for it goes on.
- **Replacing a setup's file**: the version it replaces is kept nowhere.
- **Taking an entry out of the queue** asks only when its file is a copy that was queued for these runs: that copy
  goes with it. An entry of a setup's file is taken out without asking.
- **Dismissing a notification** asks only when a machine still waits on it: afterwards it could no longer be
  answered from the list. One that is only to be read is put away without asking.

Your own clicks in the dashboard go through the same tools and are never asked twice: the question is only for a
step somebody else wants to make.

**This is a guard, not a lock.** It keeps an AI that works through the tools from moving your machine without you.
It is not a login: a program on your computer that is out to do harm can do what you can do. And it is not the
emergency stop: an AI's hold or reset needs the app, the network and the machine's controller to work. Stay with
the machine while it runs, as [Safety and liability](../README.md#safety-and-liability) says.

## Working together

- **Who is here.** An AI appears in the dashboard's top bar with its name and what it is doing, from its first
  call. Its menu goes to the machine or setup it works at.
- **One AI at a time.** A second one is told who is at work and waits; a place is free again when its AI has been
  quiet for three minutes or ended its session.
- **Send away.** From the AI's mark: it stops at once, a step it waits for is not done, and it comes back only when
  you tell it to. What it did stays as it is, and a job that runs goes on.
- **It hears what you did.** An AI's next answer ends with what you did since its last call and what the machines
  reported, so it does not work on what is no longer true.
- **You see what it did.** Every step shows in the open dashboard at once, as your own would in a second window;
  what an AI did at a machine is also written into that machine's console with its name.
- **It brings its own know-how.** The server offers guides (`list_guides`, also as prompts and resources of the
  server): working together, safety at the machine, running a job, setups and the queue, watching a job, trouble.

After the app was started again, an AI is told so with its next answer: the connections to the machines ended with
the restart, and a program that was loaded is gone.

## What has no tool

What belongs to one browser or to the app's installation stays in the dashboard: the look and the language, the
system's own notifications, which panel is open, installing an update. So do the three things only you may do to an
AI: answering its question, sending it away, and asking it back. A file is given to a tool as a path on the
computer the app runs on, or as text; choosing one from the disk of the browser is the dashboard's. From a path a
tool reads program files only (`.nc`, `.gcode`, `.ngc`, `.tap`, `.txt`, `.cnc`, up to 100 MB), so nobody reads
another file of your computer through a setup.

## For scripts

The same tools can be called by a script on the computer the app runs on: `POST /api/tools/<name>` with the
arguments as a JSON object, the tool's JSON answer back, or the reason as plain text with status 422.

```sh
curl -X POST http://localhost:5185/api/tools/get_machine -d '{"machine":"Z1"}'
```

**This door is closed unless you open it** (`--TinkerCNC:ScriptApi=true`, or `ScriptApi` in the `TinkerCNC`
section of `appsettings.json`). Whoever calls there acts as you: a step that waits for your click when an AI asks
is done at once. Open it only on a computer where you trust every program, an AI with a terminal included.

## The tools

<!-- tools:start -->
100 tools. "reads" changes nothing; "on its own" an AI does without asking; "your click" waits for you when an AI asks.

### Start

| Tool | What it does | Step |
|---|---|---|
| `get_briefing` | Read the briefing | reads |
| `get_status` | Read the app's status | reads |
| `list_guides` | List the guides | reads |
| `get_guide` | Read a guide | reads |

### Working together

| Tool | What it does | Step |
|---|---|---|
| `set_activity` | Say what you are doing | on its own |
| `get_presence` | See who is here | reads |
| `join_dashboard` | Come back after being sent away | on its own |

### Machines

| Tool | What it does | Step |
|---|---|---|
| `list_machines` | List the machines | reads |
| `get_machine` | Read a machine's state | reads |
| `find_machine` | Ask an address for a machine | reads |
| `add_machine` | Add a machine by its address | on its own |
| `remove_machine` | Remove a machine from the list | on its own |
| `connect_machine` | Connect to a machine | on its own |
| `disconnect_machine` | Disconnect from a machine | your click |

### Controls

| Tool | What it does | Step |
|---|---|---|
| `hold_machine` | Hold a machine | on its own |
| `resume_machine` | Let a held machine go on | your click |
| `home_machine` | Home a machine | your click |
| `unlock_machine` | Clear a machine's alarm | your click |
| `reset_machine` | Reset a machine | on its own |
| `jog_machine` | Jog the head | your click |
| `move_machine` | Move the head to a position | your click |

### Air and bed cleaning

| Tool | What it does | Step |
|---|---|---|
| `get_air` | Read the air and the bed cleaning | reads |
| `start_air` | Switch the air on | your click |
| `stop_air` | Switch the air off | on its own |
| `start_bed_cleaning` | Clean the bed | your click |
| `stop_bed_cleaning` | End the bed cleaning early | your click |

### Console

| Tool | What it does | Step |
|---|---|---|
| `get_console` | Read a machine's console | reads |
| `send_command` | Send a command to a machine | your click |
| `clear_console` | Clear a machine's console | on its own |
| `set_console_status_reports` | Log the status reports | on its own |

### Notifications

| Tool | What it does | Step |
|---|---|---|
| `list_notifications` | List the notifications | reads |
| `answer_notification` | Answer a notification | your click |
| `dismiss_notification` | Dismiss a notification | your click |
| `clear_notifications` | Remove answered notifications | on its own |

### Programs

| Tool | What it does | Step |
|---|---|---|
| `get_program_lines` | Read lines of the program | reads |
| `list_machine_files` | List the programs on the machine | reads |
| `load_program_file` | Load a program from this computer | on its own |
| `load_program_text` | Load a program given as text | on its own |
| `load_machine_program` | Load a program from the machine | on its own |
| `load_setup_file` | Load a setup's file | on its own |
| `load_last_run` | Load the last job again | on its own |
| `set_start_operation` | Choose where the job begins | on its own |
| `clear_program` | Forget the loaded program | on its own |
| `refetch_program` | Fetch the running program again | your click |

### Job

| Tool | What it does | Step |
|---|---|---|
| `get_job` | Read the job | reads |
| `set_job_options` | Change the start options | on its own |
| `center_z_probe` | Probe in the middle of the program | on its own |
| `start_job` | Start the job | your click |
| `pause_job` | Pause the job | on its own |
| `resume_job` | Resume the job | your click |
| `stop_job` | Stop the job | on its own |
| `stop_held_job` | Stop a held job | your click |
| `save_job_to_setup` | Save the job to a setup | on its own |
| `save_job_as_setup` | Save the job as a new setup | on its own |
| `save_job_changes` | Save the options to the setup | on its own |
| `revert_job_changes` | Put the setup's options back | on its own |
| `load_lost_job` | Load the job that was cut off | on its own |
| `set_resume_measuring` | Measure the tool again when resuming | on its own |
| `discard_lost_job` | Forget the job that was cut off | your click |

### Queue

| Tool | What it does | Step |
|---|---|---|
| `list_queue` | Read the queue | reads |
| `get_queue_entry` | Read an entry of the queue | reads |
| `add_to_queue` | Add a setup's file to the queue | on its own |
| `add_file_to_queue` | Add a file from this computer to the queue | on its own |
| `remove_queue_entry` | Take an entry out of the queue | your click |
| `move_queue_entry` | Move an entry in the queue | on its own |
| `set_queue_repeat` | Set how often an entry runs | on its own |
| `retry_queue_entry` | Retry a failed entry | on its own |
| `keep_queue_entry` | Keep a queued file in its setup | on its own |
| `clear_queue` | Clear the queue | your click |
| `start_queue` | Start the queue | your click |
| `resume_queue` | Give the go to the queue's job | your click |
| `stop_queue` | Stop the queue | your click |

### Setups

| Tool | What it does | Step |
|---|---|---|
| `list_setups` | List the setups | reads |
| `get_setup` | Read a setup | reads |
| `get_setup_file` | Read a setup's file | reads |
| `create_setup` | Create a setup | on its own |
| `edit_setup` | Change a setup's name or notes | on its own |
| `set_setup_options` | Change a setup's start options | on its own |
| `delete_setup` | Delete a setup (to the bin) | on its own |
| `restore_setup` | Restore a setup from the bin | on its own |
| `delete_setup_forever` | Delete a setup for good | your click |
| `add_setup_file` | Add a file to a setup | on its own |
| `replace_setup_file` | Replace a setup's file | your click |
| `delete_setup_file` | Delete a setup's file (to the bin) | on its own |
| `restore_setup_file` | Restore a setup's file from the bin | on its own |
| `delete_setup_file_forever` | Delete a setup's file for good | your click |

### Camera and recordings

| Tool | What it does | Step |
|---|---|---|
| `get_camera` | Read the camera's state | reads |
| `get_camera_picture` | Look at the camera's picture | reads |
| `start_camera` | Start the camera | on its own |
| `stop_camera` | Stop the camera | on its own |
| `save_snapshot` | Save a snapshot | on its own |
| `start_recording` | Start a recording | on its own |
| `stop_recording` | Stop the recording | on its own |
| `list_recordings` | List the recordings | reads |

### Recordings on the machine

| Tool | What it does | Step |
|---|---|---|
| `get_machine_recording` | Look at the machine's recording | reads |
| `open_machine_recording` | Play a recording of the machine | on its own |
| `pause_machine_recording` | Pause the machine's recording | on its own |
| `resume_machine_recording` | Resume the machine's recording | on its own |
| `seek_machine_recording` | Go to a place in the machine's recording | on its own |
| `close_machine_recording` | Close the machine's recording | on its own |
<!-- tools:end -->

## For developers: adding a tool

The server is the project `src/TinkerCNC.MCP`. A tool is a method in one of its `*Tools.cs` classes; the tests in
`McpToolRuleTests` hold every tool to the rules below, and a tool that is not listed in this file fails a test.

- **Thin.** A tool reads its parameters, asks for the user's click where the step is theirs, calls a service of
  `TinkerCNC.Host` and returns a small answer. A check the dashboard needs too lives in the service, not in the tool
  and not in a component.
- **Named for what it does**, in snake_case with the verb first. `get_`, `list_` and `find_` only read
  (`ReadOnly = true`) and nothing else does; `delete_`, `remove_` and `clear_` say `Destructive = true`. Every tool
  has a title and a description for somebody who has never seen the app, and every parameter is explained. A machine
  is the parameter `machine`, by address or name.
- **Whose step it is** is decided for every tool that changes something, with one of two marks:
  `[UserStep]`: the tool calls `workspace.ConfirmAsync(…)` after its checks and before it acts, and its description
  ends with `UserStepAttribute.Note`; or `[OwnStep("why")]`: an AI may do it alone, and the reason says why it can
  neither move a machine nor lose anything for good. Read the service down to what is sent to the machine before
  you write that reason. When in doubt, it is the user's step. A user's step that asks only in some cases says so
  in the open for the others (`workspace.NothingToAsk()`); one that neither asks nor says that fails loudly.
- **A file comes as a path** and is read through `GivenFiles`, which takes program files only.
- **The answer** is an object written as JSON in snake_case through `workspace.Run(…)`: ids, names and what changed.
  A reading tool takes a range or a filter where the thing can be long.
- **A refusal** is the service's own exception with its text. An AI reads it in English; the dashboard gets the
  same exception and shows it in its language.
- **What a person reads** from a tool (the step in the question, its wording, what the AI is doing) comes from the
  project's language files through `McpTexts.Of("Key")`, in all four languages.
- **The dashboard calls the tool**: `await Dashboard.Call("jog_machine", new { machine = Session.Address, x = 10 })`
  (`Services/Dashboard.cs`). A component changes nothing on a machine or in the library any other way; what it shows
  it still reads from the services directly.

Who is acting is known for every call: the dashboard and the script door act as the user, a session of the MCP
server as the AI it named itself. Where nothing says who is calling, it counts as an AI, so a forgotten case asks
once too often rather than once too rarely.
