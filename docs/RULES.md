# Lockstep rules

This is the spec the simulation implements. If the code and this file disagree, one of them is a bug.

## The tick

Every robot runs one instruction per tick, all at the same time (`MOVE d n` and `WAIT n` take n ticks; `REPEAT` and `END` take none). A tick has three phases:

1. **Decide.** Each robot looks at the state from the *start* of the tick and picks an action. That includes `JIF` conditions: `JIF BLOCKED E` sees a robot that is about to move away as still there. Requests that compete (signals, locks and tools, crates at an input, room on a shelf or in an assembler) are then granted (see *Fairness*).
2. **Move.** All moves are resolved together:
   - Two robots ending on the same tile: **collision**.
   - Moving into a robot that isn't moving: **collision**.
   - Two robots swapping tiles: **collision**.
   - Moving into a wall, off the map, or into a shelf, assembler, tool rack or closed door: **collision**.
   - Following a robot that's moving away, and rotating loops of 3 or more robots: allowed.
   - Then anyone standing on a press that is down in the new frame is **crushed**.
3. **Apply.** Assemblers work first, then grabs, drops, jumps and the rest happen. `SIGNAL`, `UNLOCK`, crates put on a shelf and parts loaded into an assembler only take effect from the **next** tick, so a robot never reacts to something another robot did in the same tick. That keeps the result independent of robot order. Crates delivered to the same output in the same tick are checked oldest first.

Crates on the floor don't block movement.

## Instructions

| Instruction | Ticks | Effect |
|---|---|---|
| `MOVE N\|E\|S\|W [n]` | n | Move n tiles (default 1), one per tick. Each step is checked for collisions like a separate MOVE. |
| `GRAB [d]` | 1+ | Pick up the crate on this tile, or with a direction, reach into the next tile: an input, a shelf or an assembler. Waits until there is a crate to take (see *Factory components*). Error if there's nothing there or you're already carrying one. |
| `DROP [d]` | 1+ | Put the crate down here, or with a direction, into the next tile: an output, a shelf or an assembler bay. On an output it's delivered and checked. Waits while a shelf is full or an assembler is busy. Error onto an input, onto another crate, on a press or in a doorway, or when carrying nothing. |
| `WAIT n` | n | Do nothing. |
| `JMP label` | 1 | Jump. |
| `JIF cond label` | 1 | Jump if `cond` is true. `HELD` (carrying), `CRATE` (crate on this tile, or ready at this input), `BLOCKED d` (the next tile in direction d is a wall, a shelf, assembler or rack, a closed door, or has a robot on it), `SAFE d` (driving onto the next tile in direction d with your next instruction won't put you under a press that's down), `ON p` (standing on pad or plate p, such as `ON A` or `ON D`), `>n` `<n` `=n` (carried value; false if empty). Prefix `!` to negate. |
| `REPEAT [n]` ... `END` | 0 | Run the lines between n times, or forever with no n. Blocks nest. The robot passes REPEAT and END without spending a tick. |
| `SIGNAL ch` | 1 | Add 1 to channel `ch`. |
| `AWAIT ch` | 1+ | Wait until `ch` is above 0, then take 1 from it. |
| `LOCK m` | 1+ | Wait until nobody holds `m`, then take it. Error if you already hold it, or if `m` is a tool and you aren't next to its rack. |
| `UNLOCK m` | 1 | Release `m`. Error if you don't hold it, or if `m` is a tool and you aren't next to its rack. |
| `HALT` | 1 | Stop. Running off the end of the program also halts. |

Syntax: one instruction per line. Indentation is free. `label:` can sit before an instruction on the same line. `;` starts a comment. Instructions and directions are case-insensitive. Channel and lock names are shared across all robots and are case-insensitive.

Each level's `allow:` line decides which instructions are unlocked. `END` comes with `REPEAT`.

### REPEAT blocks

- `REPEAT n` with n from 1 to 9999 runs its block n times. A bare `REPEAT` loops forever, like `top: ... JMP top` but without the tick that JMP costs.
- Reaching `REPEAT` (by falling into it or jumping to a label on its line) starts its count again.
- `JMP` and `JIF` may jump out of a block, or to a label inside the same block. Jumping into a block from outside is a compile error, because it would skip the `REPEAT` that sets the count. A label just before `END` works like *continue*.
- A block with no instructions in it is a compile error, and so are an unmatched `REPEAT` or `END`.

## Factory components

Declared below the map, each with a letter that is placed on the map. Shelves, assemblers and tool racks are solid: robots work them from the next tile with `GRAB d` / `DROP d` (or `LOCK` / `UNLOCK`).

- **Shelf** `shelf S: capacity 2; fifo` (or `stack`). Holds up to `capacity` crates (at most 4). `GRAB d` takes the oldest crate (`fifo`, the default) or the newest (`stack`), and waits while it's empty. `DROP d` adds one, and waits while it's full. A crate put on the shelf can be taken from the next tick.
- **Door** `door D:` with one or more plates `d` (the same letter in lower case) on the map. The door is open for a whole tick if, at the start of it, a robot is standing on one of its plates or in the doorway, so a door never closes on a robot. While shut it's a wall. You can't drop a crate in a doorway.
- **Assembler** `assembler M: from W E; time 3; add 0`. One bay for each side listed. `DROP d` loads the bay on the side you are standing, and waits while that bay is full or the assembler is busy. When every bay holds a crate, it works for `time` ticks, then holds one new crate worth the sum of the parts plus `add`. `GRAB d` from any side takes it, and waits until it's ready. Assembled crates are numbered after the test case's crates. Error if you load it from a side without a bay.
- **Tool rack** `rack H: tool hammer`. The tool is a lock called `hammer`, but `LOCK hammer` and `UNLOCK hammer` only work next to the rack. Outputs and assemblers can need tools: `output Z: tools hammer saw` means a robot can only deliver there while holding both, and an assembler with `tools` can only be loaded and unloaded by a robot holding them. Error otherwise.
- **Press** `press P: period 5; down 2`. Robots can drive across it. It is down in `down` frames out of every `period`. Where it starts in its cycle is 0 in test case 0 and random in the others, like crate gaps. A robot on it in a frame where it is down is **crushed**. You can't drop a crate on it. `JIF SAFE d` tells you if driving onto it next is safe.

The run is won when every crate has been delivered, counting the parts of an assembled crate as used up.

## Fairness

When several robots wait on the same channel, lock or tool, or reach for the same input, shelf or assembler, the one that has waited longest wins. Ties go to the lowest robot number. That's deterministic, and it means two robots taking turns on one lock both make progress.

## Ways to fail

| Failure | When |
|---|---|
| Collision | See *Move* above. |
| Deadlock | Every robot that hasn't halted is waiting on something nobody can provide: a signal, a lock or tool, an input that has run out, a shelf, or an assembler that isn't working. The failure includes a wait graph showing who waits on what (and who holds each lock or tool). |
| Runtime error | An instruction can't run (see the table above). |
| Wrong output | An output's `accept` filter rejects the crate, or an `ordered` output receives a crate older than one it already has. |
| Stalled | Every robot has halted and crates are still undelivered. |
| Crushed | A robot was on a press when it came down. |
| Timeout | The level's `tick-limit` is reached. Usually a livelock. |

A run is won the moment every crate has been delivered.

## Test cases

- Each level has `tests:` visible cases plus one hidden case.
- Visible seeds come from the level id, so every player sees the same cases. The hidden seed is chosen at submit time.
- **Case 0 has no jitter:** every gap is `GapMin` and the first crate arrives at `start`. The other cases draw each gap from `GapMin..GapMax`. A solution that counts ticks with `WAIT` can pass case 0 and fail the rest. That's on purpose: it's the Rush Hour lesson.
- Crate ids follow arrival order (tick, then input order, then sequence). `ordered` outputs compare these ids.

## Scoring

Lower is better for all three:
- **Cycles:** ticks taken by the slowest visible case.
- **Size:** total instructions across robots. Labels, comments and `END` are free. `MOVE E 5` counts once, and `REPEAT` counts once.
- **Crew:** robots with any code.

## Level file format

```
id: 06-rush-hour            ; must match the file name
title: Rush Hour
brief: Shown to the player. Repeat the key for more lines.
allow: MOVE GRAB DROP JMP WAIT HALT SIGNAL AWAIT    ; or "all"
tests: 3
tick-limit: 800
par: cycles 60; size 16; crew 2                 ; score targets: each one met earns a gold mark

map:
#########
#A1...2Z#
#########

input A: random 5 1..9; gap 3..14; start 0     ; or: values 3 1 4; batch n makes n arrive at once
output Z: accept all; ordered                  ; accept all | >n | <n | =n; tools a b
shelf S: capacity 2; fifo                      ; see Factory components
door D:
assembler M: from W E; time 3; add 0
rack H: tool hammer
press P: period 5; down 2
```

Map characters: `#` or space is wall, `.` is floor, `1`–`9` are robot starts (standing on floor), and `A`–`Z` are inputs, outputs and factory components declared below the map. `a`–`z` are plates for the door with the same letter. The map ends at a blank line. Lines starting with `;` are comments.

## Solution file format (`.lks`)

```
@1
MOVE W
GRAB
@2
AWAIT ready
```

Line numbers in errors are counted within each robot's section.
