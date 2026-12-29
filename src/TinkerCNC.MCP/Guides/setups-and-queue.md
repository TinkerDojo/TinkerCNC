---
title: Setups and the queue
summary: Keeping work as setups (files, notes, start options) and running several jobs in a row with the queue and its go.
---
# Setups and the queue

## Setups

A setup is a named piece of work the user comes back to: its G-code files, notes, and the start options the files
run with. Everything here is yours to do, except what cannot be taken back: deleting for good, and replacing a file.

| To | Tool |
|---|---|
| Find one | `list_setups` (with a filter), then `get_setup` |
| Read a file's facts or lines | `get_setup_file` |
| Make one | `create_setup`, then `add_setup_file` for each file |
| Change name, notes, options | `edit_setup`, `set_setup_options` |
| Put a newer version of a file in | `replace_setup_file` (the file keeps its place and its history; the old version is kept nowhere, so it is the user's step) |
| Keep the program on a job card | `save_job_to_setup`, `save_job_as_setup` |
| Remove | `delete_setup`, `delete_setup_file`: they go to the bin and can be restored |

- Names are unique. When a name is taken, pick another or ask; do not add "(2)" on your own to something the user
  will look for by name.
- The notes are the user's memory of the work: stock, clamping, tools. Add to them; do not rewrite them.
- A setup's options are the ones a job gets when one of its files is loaded. Changing them changes every later run
  of every file of the setup: say so.
- `delete_setup_forever` and `delete_setup_file_forever` are the user's steps. Offer the bin first. A setup that a
  queue still names cannot be deleted for good.
- A file is read from a path only when it is a program file (.nc, .gcode, .ngc, .tap, .txt, .cnc).

## The queue

Each machine has a queue: files that run one after the other, each with the options of its setup as they are when
it starts, each a number of times.

| To | Tool |
|---|---|
| See it | `list_queue` |
| Add a setup's file | `add_to_queue` |
| Add a file from this computer for these runs only | `add_file_to_queue` (it runs with a setup's options) |
| Order, repeats, remove | `move_queue_entry`, `set_queue_repeat`, `remove_queue_entry` |
| Keep a queued copy in its setup | `keep_queue_entry` |
| Try a failed entry again | `retry_queue_entry`, from the beginning or from an operation |

All of that is yours: nothing runs before a start. One exception: an entry whose file is a copy for these runs only
loses that copy when it is taken out, so `remove_queue_entry` asks the user for it. Keep it first if it is needed.

### Starting, the go, stopping: the user's

- `start_queue` starts the first entry that waits.
- **Every queued job waits for the go before anything moves.** The machine stands still, held, right after the
  start; the user puts the piece in place and gives the go at the machine's button or in the dashboard.
  `resume_queue` is that go as a tool: the user's step, and only they know whether the piece is in.
- `stop_queue` stops the running job and leaves the machine in a known state: it is reset, unlocked and **homed**.
  The head moves, so it is the user's step. To stop motion at once, use `hold_machine`. A job that waits for the go
  is held already: ending it is `stop_queue` or `stop_held_job` (the user's), or `reset_machine` (yours).
- `clear_queue` empties the queue and its count for good: the user's step.

### What to know before you queue

- A setup whose work origin is "where the head is now" cannot be queued: after the first job the head is somewhere
  else.
- The Z probe point is the setup's, for every file of it. Make sure with the user that there is material at that
  point for each file.
- The queue stops when a job fails (an alarm, a stop, a lost connection, a job that ended early). The entry stays,
  marked failed with the reason. Read the reason before you propose a retry, and see `trouble`.
- `start_job` on the job card makes that job the queue's first entry and runs it at once; entries after it wait
  for the go as usual.
