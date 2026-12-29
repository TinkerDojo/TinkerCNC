---
title: Watching a job
summary: While a machine runs: what to read and how often, what a waiting tool change means, when to stop it yourself.
---
# Watching a job

Watching is reading. You can do all of it without the user, and you should not flood the machine while you do.

## What to read

| Question | Tool |
|---|---|
| Is it running, where, how long still? | `get_job`: line, percent, the operation, time left |
| What state is the machine in? | `get_machine`: Run, Hold, Pause, Alarm, Idle; positions; the tool |
| Does it wait for somebody? | `list_notifications`: a tool change to confirm, the queue's go, an alarm |
| What did it say? | `get_console`, the last lines |
| What does it look like? | `get_camera_picture` (switch the camera on with `start_camera` first) |

- Once every 30 to 60 seconds is plenty for a job of minutes or hours. Each answer also brings "Since your last
  call": what the machine reported in between, so nothing is lost between two looks.
- Say what you are doing (`set_activity` with the machine), so the user sees that somebody watches.
- The time left is an estimate from the program's feeds, scaled by the feed override. Tool changes and probing take
  longer than a number can know.
- When `get_job` shows no program for a job that runs, the app fetches it from the machine by itself.
  `refetch_program` asks for it again and is the user's step: during the download the machine takes no hold and no
  stop.

## It waits: tool changes and the go

A job stops and waits when the program asks for a tool the machine cannot change to by itself, when probing needs
the probe, and, in a queue, before every job. `list_notifications` shows what is asked.

- Tell the user what the machine waits for and which tool it names.
- `answer_notification` confirms it. It is the user's step, always: confirming a tool change tells the machine that
  the tool **is in the spindle**. Only somebody standing at it knows.
- Do not let a waiting job make you impatient. A machine that waits is safe.
- Leave what a machine still waits on in the list. `dismiss_notification` is for what has been read; for one that
  still waits it asks the user, as they could no longer answer it from the list.

## When you stop it yourself

Without asking, at once:

- the state is Alarm and something still moves or turns according to what you read,
- a position lies outside what the program's bounds and the work origin allow,
- the picture shows what should not be there: a loose piece, a broken tool, smoke, a hand,
- the user writes anything like "stop".

`hold_machine` stops motion and keeps the job (the spindle keeps turning). `stop_job` ends the job; while the
machine is held it is refused for you, as the stop would let go of the hold. `reset_machine` halts everything and
locks the machine. Then say what you saw and what you did. Going on is the user's step.

When you are not sure whether something is wrong: `hold_machine`, then ask. A hold costs nothing.

## When it ends

- Finished: `get_job` shows no run any more; a queue goes on to its next entry and waits for the go.
- Ended early (a stop, an alarm, the connection lost): the app keeps where it was. `get_job` then offers the lost
  job with the line it reached. See `trouble` before you propose to pick it up.
- A time-lapse or a recording that ran is listed by `list_recordings`.
