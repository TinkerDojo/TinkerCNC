---
title: When something goes wrong
summary: Alarm, a lost connection, a job that stopped, a failed queue entry, a refusal you do not understand: what to read, what to say, what not to do.
---
# When something goes wrong

First: **nothing here is urgent once the machine stands still.** Read, say what you see, let the user decide.
The steps that get a machine going again are all theirs.

## The machine is in Alarm

- `get_machine` gives the alarm's words; `get_console` shows what led to it; `list_notifications` holds it too.
- Usual causes: a limit switch was reached (a move beyond the travel, or the machine was not homed), a probe did
  not find the stock or touched too early, the emergency stop was pressed, a reset.
- In Alarm the machine is locked. `unlock_machine` forgets the alarm; after a reset or a hit limit it no longer
  knows exactly where it is, so `home_machine` follows. Both are the user's steps: say what you think happened and
  what they should look at before they click (is the tool free of the piece? is anything bent?).
- Do not propose "unlock and try again" for an alarm you cannot explain.

## The connection is lost

- `get_machine` says not connected, and a job that ran is marked as lost in `get_job`. The machine may still be
  running the program from its own storage: the app just cannot see it.
- `connect_machine` is yours. When the connection is back, the app finds a job that still runs and shows it again.
- When connecting fails although the machine is on, another program may hold its connection: tell the user.
- Switched off and on again: its positions are only good once it has homed.

## The job ended early

The app keeps where a job was (program, line, work zero) when it ends by a stop, an alarm or a lost connection.
`get_job` offers it as the lost job.

- `load_lost_job` prepares a copy of the program that brings the machine back to that line: the tool of that
  line, up to a safe height, across, spindle on, down into the cut at the program's own slow feed, then on.
  Loading is yours; starting it is the user's, as every start.
- It is refused when the machine's Z zero or the tool's measured length is no longer what the job stopped with:
  every height would be off. The refusal says by how much. Do not try to "fix" this with commands.
- Before the user starts it they must know: the piece must not have moved; the tool must be the same one or be
  measured again (measuring the tool again is on unless it was switched off: `set_resume_measuring`).
- Or begin at a tool operation instead (`running-a-job`, "Starting in the middle"): cleaner when the stop was
  between two operations.
- `discard_lost_job` forgets it for good: the user's step.

## A queue entry failed

`list_queue` marks it with the reason. The queue has stopped. `retry_queue_entry` puts the entry back, from the
beginning or from the operation it was in; `remove_queue_entry` drops it (a copy that was queued for these runs
only goes with it, so the user is asked then). Ask which of the two they want. The queue goes on only with
`start_queue`, the user's step.

## A tool refuses

- "Needs the user's click, but no dashboard is open": ask the user to open TinkerCNC.
- "The user declined": that was a no. Ask what they want instead; do not call it again.
- "Another AI is working": one at a time. Tell the user.
- "The user sent you away": stop, say what is unfinished, wait until they ask you back (`join_dashboard`).
- A refusal that names a state ("the machine is Run", "no program is loaded"): believe it, read the state again
  (`get_machine`, `get_job`), and do the step that is missing.
- A refusal you do not understand: quote it to the user word for word.

## What you never do to get out of trouble

- Send motion or settings through `send_command` because the proper tool was refused.
- Unlock, home, resume or restart "to see whether it works".
- Tell the user that something is fine because the numbers look fine. Say what the numbers are, and that you cannot
  see the machine.
