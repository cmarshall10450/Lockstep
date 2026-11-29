# Lockstep rules

This is the spec the simulation implements. If the code and this file disagree, one of them is a bug.

## The tick

Every robot runs one instruction per tick, all at the same time (`MOVE d n` and `WAIT n` take n ticks; `REPEAT` and `END` take none). A tick has three phases:

1. **Decide.** Each robot looks at the state from the *start* of the tick and picks an action. That includes `JIF` conditions: `JIF BLOCKED E` sees a robot that is about to move away as still there. Requests for signals and locks are then granted (see *Fairness*).
2. **Move.** All moves are resolved together:
   - Two robots ending on the same tile: **collision**.
   - Moving into a robot that isn't moving: **collision**.
   - Two robots swapping tiles: **collision**.
   - Moving into a wall or off the map: **collision**.
   - Following a robot that's moving away, and rotating loops of 3 or more robots: allowed.
3. **Apply.** Grabs, drops, jumps and the rest happen. `SIGNAL` and `UNLOCK` only take effect from the **next** tick, so a robot never reacts to something another robot did in the same tick. That keeps the result independent of robot order.

Crates on the floor don't block movement.

## Instructions

| Instruction | Ticks | Effect |
|---|---|---|
| `MOVE N\|E\|S\|W [n]` | n | Move n tiles (default 1), one per tick. Each step is checked for collisions like a separate MOVE. |
| `GRAB` | 1 | Pick up the crate on this tile. On an input, waits until the next crate has arrived. Error if there's nothing here (off an input) or you're already carrying one. |
| `DROP` | 1 | Put the crate down. On an output it's delivered and checked. Error onto an input, onto another crate, or when carrying nothing. |
| `WAIT n` | n | Do nothing. |
| `JMP label` | 1 | Jump. |
| `JIF cond label` | 1 | Jump if `cond` is true. `HELD` (carrying), `CRATE` (crate on this tile, or ready at this input), `BLOCKED d` (the next tile in direction d is a wall or has a robot on it), `ON p` (standing on pad p, such as `ON A`), `>n` `<n` `=n` (carried value; false if empty). Prefix `!` to negate. |
| `REPEAT [n]` ... `END` | 0 | Run the lines between n times, or forever with no n. Blocks nest. The robot passes REPEAT and END without spending a tick. |
| `SIGNAL ch` | 1 | Add 1 to channel `ch`. |
| `AWAIT ch` | 1+ | Wait until `ch` is above 0, then take 1 from it. |
| `LOCK m` | 1+ | Wait until nobody holds `m`, then take it. Error if you already hold it. |
| `UNLOCK m` | 1 | Release `m`. Error if you don't hold it. |
| `HALT` | 1 | Stop. Running off the end of the program also halts. |

Syntax: one instruction per line. Indentation is free. `label:` can sit before an instruction on the same line. `;` starts a comment. Instructions and directions are case-insensitive. Channel and lock names are shared across all robots and are case-insensitive.

Each level's `allow:` line decides which instructions are unlocked. `END` comes with `REPEAT`.

### REPEAT blocks

- `REPEAT n` with n from 1 to 9999 runs its block n times. A bare `REPEAT` loops forever, like `top: ... JMP top` but without the tick that JMP costs.
- Reaching `REPEAT` (by falling into it or jumping to a label on its line) starts its count again.
- `JMP` and `JIF` may jump out of a block, or to a label inside the same block. Jumping into a block from outside is a compile error, because it would skip the `REPEAT` that sets the count. A label just before `END` works like *continue*.
- A block with no instructions in it is a compile error, and so are an unmatched `REPEAT` or `END`.

## Fairness

When several robots wait on the same channel or lock, the one that has waited longest wins. Ties go to the lowest robot number. That's deterministic, and it means two robots taking turns on one lock both make progress.

## Ways to fail

| Failure | When |
|---|---|
| Collision | See *Move* above. |
| Deadlock | Every robot that hasn't halted is waiting on a signal, a lock, or an input that has run out. The failure includes a wait graph showing who waits on what (and who holds each lock). |
| Runtime error | An instruction can't run (see the table above). |
| Wrong output | An output's `accept` filter rejects the crate, or an `ordered` output receives a crate older than one it already has. |
| Stalled | Every robot has halted and crates are still undelivered. |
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

map:
#########
#A1...2Z#
#########

input A: random 5 1..9; gap 3..14; start 0     ; or: values 3 1 4
output Z: accept all; ordered                  ; accept all | >n | <n | =n
```

Map characters: `#` or space is wall, `.` is floor, `1`–`9` are robot starts (standing on floor), and `A`–`Z` are inputs or outputs declared below the map. The map ends at a blank line. Lines starting with `;` are comments.

## Solution file format (`.lks`)

```
@1
MOVE W
GRAB
@2
AWAIT ready
```

Line numbers in errors are counted within each robot's section.
