---
title: Safety at the machine
summary: Before the first step at a machine. What can go wrong with a spinning tool, what you must not assume, and how to stop.
---
# Safety at the machine

The machine cuts metal and wood with a tool that spins at many thousand turns a minute. It does what it is told,
also when that is wrong. Nothing in the app knows where the clamps are, how big the stock really is, or whether a
hand is in the way.

## You cannot see it

- You read numbers: positions, a state, a line of the program. They say where the head is, not what is around it.
- `get_camera_picture` shows the work area when the camera is on. Look before you propose a move, and again when
  something is unclear. A picture is a moment, and a camera does not show everything.
- When you do not know, ask the user to look. "Is the probe in the spindle?" is a good question; assuming it is not.

## Stopping is always yours

| Tool | What it does | Afterwards |
|---|---|---|
| `hold_machine` | Feed hold: motion stops at once, the spindle keeps turning | `resume_machine` goes on (the user's step) |
| `pause_job` | The machine finishes the moves it already holds, then waits | `resume_job` goes on (the user's step) |
| `stop_job` | Ends the running program for good. Refused for you while the machine is held: use `reset_machine` | The job can be started again, or picked up at the line it stopped |
| `reset_machine` | Halts everything and locks the machine in an alarm | The user unlocks and homes it |

Use them without asking when something looks wrong: a state that says Alarm, a position outside what the program
should reach, the user writing "stop". Stop first, explain after. A stopped job costs minutes; a crash costs the
tool, the piece or more.

**These tools do not replace the emergency stop on the machine.** They need the app, the network and the machine's
controller to work. Tell the user so when it matters.

## Before a step that moves

The user clicks, but you propose. Do not hand them a question you would not answer with yes yourself.

- **State**: `get_machine` says Idle, and nothing is playing. A machine in Alarm must be unlocked and homed by the
  user first; find out why it alarmed before you propose that.
- **Homed**: after switching on or after an alarm the machine does not know where it is until it has homed.
- **Where things are**: a jog or a move goes in a straight line. Is the tool above the stock and the clamps? When
  in doubt, up first (Z), then across.
- **The work origin and Z zero** are where the program's zero lies on the stock. A program started with the wrong
  zero cuts air, or cuts into the bed. `get_job` shows what the start will do about them; read it to the user.
- **The right tool** is in the spindle, and it is as long as the machine thinks: a tool that was put in by hand may
  not have been measured yet.
- **The program**: its bounds fit the stock and the machine's travel; its tools are the ones that are there.

## What never to do

- Never work around a refusal. If a step was declined or refused, there was a reason: say it and stop.
- Never send G-code that moves through `send_command` to do what a tool would have asked the user for in clearer
  words. `send_command` shows the user the raw text only.
- Never answer a machine's question for the user by guessing. A waiting tool change means: somebody has to put that
  tool in. Only the user knows whether they did.
- Never start anything because it would be convenient "while the user is away". No dashboard, no motion.
- Never change settings of the machine's firmware unless the user asked for exactly that.

## When something went wrong

1. Stop (`hold_machine` or `reset_machine`), unless the machine has stopped already.
2. Read: `get_machine` (state, the alarm's words), `list_notifications`, the end of `get_console`.
3. Say plainly what you see and what you do not know. Do not unlock, home or resume to "see if it works".
4. The guide `trouble` has the usual causes.
