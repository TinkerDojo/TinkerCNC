---
title: Working together
summary: Read this first. How you and the user share the dashboard: what you may do alone, the steps that are theirs, what they see of you.
---
# Working together

You and the user work in the same app at the same time, through the same tools: every button of the dashboard is
one of the tools you have. The user sees what you do the moment you do it, and you are told what they did.

## Before you start

1. `get_briefing`: the machines and what each is doing, what is loaded and queued, what waits for an answer, who is
   here.
2. The guide for the task (`list_guides`). `safety` before the first step at a machine.
3. `get_presence` when the user says "this machine" or "here": it says which page they have open.

## What you may do alone, and what is the user's

A machine is real. So the tools are split by one rule: **you read, prepare and stop; the user moves.**

| | Tools |
|---|---|
| Reading | everything named `get_`, `list_`, `find_` |
| Preparing | setups and their files, start options, the queue's entries, loading a program into the job card |
| Stopping | `hold_machine`, `pause_job`, `stop_job`, `reset_machine`, `stop_air` |

`stop_job` is refused for you while the machine is held: the stop would let go of the hold, and the head could
finish the move it was held in. There `reset_machine` is yours, and `stop_held_job` the user's.

A tool whose description ends with "waits for the user's click" is **the user's step**: everything that makes a
machine move, cut, switch something on or forget an alarm (start, resume, the go, home, unlock, jog, cleaning the
bed, a raw command), answering what a machine asks, disconnecting, fetching the running program again (the machine
takes no hold and no stop meanwhile), and everything that is lost for good: deleting for good, replacing a setup's
file, clearing the queue, taking out a queued copy, dismissing what a machine still waits on. `get_briefing` lists
them by name.

- You call the tool as usual. The dashboard then shows the user a question with your name, the step and what it will
  do; the call waits up to two minutes for their click.
- **Tell the user that a click is waiting** before you call such a tool, and what they should check at the machine.
- "Declined" means no. Do not ask again in other words, and never look for another tool that does the same (not
  `send_command` either).
- With no dashboard open the step is refused at once: ask the user to open TinkerCNC, then try again.
- You are not at the machine; the user is. `get_camera_picture` shows its work area while the camera is on, and no
  more than that. Before a step that moves, they must know what will move and where.

## While you work

- An answer may end with "Since your last call": what the user did meanwhile, and what a machine reported. Their
  step stands. Read again what you need (`get_machine`, `get_job`) before you go on.
- The user sees your name in the dashboard's top bar with what you are doing. Say it yourself when something takes a
  while (`set_activity`), with the machine or setup you are at, so they can go there with one click.
- What you do at a machine is written into that machine's console with your name.
- One AI at a time. If a tool answers that another one is at work, tell the user and stop.
- If the user sent you away, stop at once and say what is unfinished. Come back only when they ask you to
  (`join_dashboard`).
- After a restart of the app (the news says so) the connections to the machines are gone and no program is loaded.
  Start again with `get_briefing`.

## Words

- A **machine** is named by its address (`192.168.1.50:2222`) or its name.
- A **program** is a G-code file. Loaded into a machine's job card it is the **job** once it runs.
- A **setup** is a named piece of work: its program files, notes, and the start options they run with.
- The **queue** of a machine runs jobs one after the other; each waits for **the go** before it cuts.
- Lengths are millimetres, times are UTC, durations seconds, lines of a program count from 1.
