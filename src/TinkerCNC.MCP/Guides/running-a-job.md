---
title: Running a job
summary: From a G-code file to a running job on one machine: load, check, set the start options, start, and what you say to the user before they click.
---
# Running a job

One program, one machine, now. For several pieces in a row see `setups-and-queue`.

## 1. Know the machine

`get_machine`: it is connected, its state is Idle, nothing is playing, and it reports its travel. Not connected:
`connect_machine` (yours). In Alarm, or switched on a moment ago: it must be unlocked and homed, which are the
user's steps; say why you ask.

## 2. Load the program

| From | Tool |
|---|---|
| A setup's file (the usual case: it brings its options) | `load_setup_file` |
| A file on this computer (.nc, .gcode, .ngc, .tap, .txt, .cnc) | `load_program_file` |
| G-code you have as text | `load_program_text` |
| A file on the machine's own storage | `list_machine_files`, then `load_machine_program` |

Loading sends nothing that moves. A file from this computer is put onto the machine only when the job starts.
To keep a program that came as a file or as text, save it to a setup: `save_job_to_setup`, `save_job_as_setup`.

## 3. Check it before anybody clicks

`get_job` gives you what the dashboard's job card shows. Read it and compare:

- **Size against travel.** The program's bounds are in work coordinates; with the work origin the start will use,
  do they lie inside the machine's travel and on the stock the user described?
- **Tools.** Which tools it asks for, in which order. Are they in the machine? A tool that is not is a manual tool
  change: the job will stop and wait for somebody to put it in.
- **Depth.** The lowest Z against the stock's thickness. A program that goes below the stock cuts the bed.
- **Time.** The estimate, so the user knows how long they stay with it.
- `get_program_lines` when something looks odd: read the lines, do not guess.

## 4. Start options

`get_job` shows them; `set_job_options` changes the ones you name. What each does to the machine at the start:

| Option | What happens |
|---|---|
| `work_origin`: `keep` | Nothing: the program's zero stays where it is on the machine now |
| `work_origin`: `bed_corner` | Zero is put at the bed's reference corner plus the offset |
| `work_origin`: `head_position` | Zero is put where the head is at the start, plus the offset |
| `work_origin`: `xyz_probe` | The machine probes the stock's corner with the probe block: the block must be in place |
| `z_probe` | The machine changes to the probe and measures the stock's top at the point you give: Z zero |
| `leveling` | The machine probes a grid over the program's area and follows the measured surface |
| `scan_margin` | The head traces the program's outline high above the stock first, to see that it fits |
| `modes` | The machine's own switches for a job (its air, its outputs); `get_job` lists the ones this machine has |
| `timelapse` | The app records the camera during the job; nothing is sent to the machine |

- Probing needs the probe in the spindle. Where the machine cannot change to it by itself, it asks for it: a tool
  change that waits for the user.
- The Z probe's point must have material under it. By default it is the middle of the program's area;
  `center_z_probe` puts it back there.
- A number outside its limits is refused, with the limits in the answer.
- Do not change an option the user set without saying so. Options that came with a setup are that setup's; whether
  a change is saved back is their choice (`save_job_changes`, `revert_job_changes`).

## 5. Start

`start_job` is the user's step. Before you call it, tell them in your own words:

1. what will run (file, time), and what the start does first (origin, probing, outline),
2. what must be true at the machine and only they can see: stock clamped, probe or tool at hand, nothing in the way,
3. that a question waits in the dashboard.

The job then starts at once. If the tool answers with a refusal, the machine did not start: read the reason
(`get_job` says why it cannot start) and fix what is yours to fix.

## 6. While it runs

See `watching-a-job`. `pause_job`, `hold_machine`, `stop_job` and `reset_machine` are yours; going on again is the
user's.

## Starting in the middle

A program with several tools can begin at one of them (`get_job` lists the operations): that is how a job that
ended early is taken up without a new file. `set_start_operation` chooses the operation for the loaded program;
`load_last_run` loads the job that ended last again, whole or from an operation. Either switches probing and the
outline off and keeps the work origin, since the piece has not moved. Ask before you switch them back on. Then
`start_job`, as always the user's step.
