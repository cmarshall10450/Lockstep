# Lockstep

A puzzle game about concurrency. You program a small crew of robots on a factory floor. Every robot runs its own program at the same time, one instruction per tick. Moving one robot is easy. The puzzles come from getting several of them to share space and hand things to each other without crashing or getting stuck.

So far the repo has:
- **The simulation:** the language, the tick engine, nine levels and a test suite, in plain C# with no Unity dependency.
- **A greybox Unity view:** the board drawn with primitive shapes, a code editor panel, and play/step/scrub controls.

## Layout

```
Assets/
  Lockstep.Sim/            the simulation (asmdef: noEngineReferences)
    Lang/                  compiler: source text -> instructions, with positioned errors
    Core/                  Simulation, MoveResolver, SimState, BoardPrinter, XorShift
    Levels/                LevelDef, LevelParser, TestCase, Solution, Evaluator (scoring)
  Lockstep.Playback/       timeline over recorded runs, smooth robot movement, level/solution files (no Unity refs)
  Lockstep.View/           greybox Unity layer: BoardView (3D board), GreyboxGame (UI), GreyboxBootstrap
  Levels/                  01-delivery.txt ... 09-sorting-office.txt
  Tests/EditMode/          NUnit tests + reference solutions (Solutions/*.lks)
Tools/
  Lockstep.Sim/            builds the same sim source outside Unity (netstandard2.1, C# 9)
  Lockstep.Playback/       same for the playback layer
  Lockstep.Sim.Tests/      runs Assets/Tests/EditMode with `dotnet test`
  Lockstep.Cli/            console runner
docs/RULES.md              the full rules spec
```

The simulation has `noEngineReferences: true`, so the compiler won't let it touch `UnityEngine`. That buys three things:
- The same code can verify leaderboard submissions headlessly.
- Tests run in milliseconds.
- Every machine gets the same result, which replays and leaderboards depend on.

## Running without Unity

You need the .NET 8 SDK.

```sh
dotnet test Tools/Lockstep.Sim.Tests

dotnet run --project Tools/Lockstep.Cli -- show Assets/Levels/06-rush-hour.txt
dotnet run --project Tools/Lockstep.Cli -- run  Assets/Levels/06-rush-hour.txt Assets/Tests/EditMode/Solutions/06-rush-hour.lks --case 1 --trace
dotnet run --project Tools/Lockstep.Cli -- eval Assets/Levels/06-rush-hour.txt Assets/Tests/EditMode/Solutions/06-rush-hour.lks
```

Try running the timing-based Handoff solution against Rush Hour. It passes case 0 and fails the jittered ones, which is the point of that level:

```sh
dotnet run --project Tools/Lockstep.Cli -- eval Assets/Levels/06-rush-hour.txt Assets/Tests/EditMode/Solutions/05-handoff.lks
```

## Playing in Unity

1. In Unity Hub, choose **Add project from disk** and pick this folder. Open it with Unity 6.3 LTS (6000.3), the version in `ProjectSettings/ProjectVersion.txt`. The project uses the Built-in render pipeline.
2. Open `Assets/Scenes/Main.unity` (or any scene) and press **Play**. `GreyboxBootstrap` builds the whole game from code, so the scene only needs a camera and a light.
4. Write code for each robot in the left panel. Then:
   - **Run** simulates the chosen test case and plays it back.
   - **< / >** step one tick; the slider scrubs; 1x–64x sets the speed.
   - **Submit** runs every case plus a hidden one and shows your score.
5. Your code is saved per level under `Application.persistentDataPath/solutions/`.

Run the tests under **Window → General → Test Runner → EditMode**. These are the same tests `dotnet test` runs.

### Building a standalone game

**File → Build Profiles → Windows → Build And Run** makes a `.exe` that runs in its own window (`Build/` is git-ignored).
- **Levels:** in the editor the greybox reads `Assets/Levels` directly. A build has no `Assets` folder, so `LevelsBuildStep` (in `Assets/Lockstep.View/Editor`) copies the level files into `Assets/StreamingAssets/Levels` just before each build and deletes the copy afterwards. `Assets/Levels` stays the only copy in the repo.
- **Shader:** the board is made of primitives created at runtime, so nothing in the scene references the Standard shader. It's in **Always Included Shaders** (Project Settings → Graphics) so builds don't strip it and draw everything magenta. If you switch to URP, include URP's Lit shader there instead.
- **Platforms:** level files are read with plain file IO, which works for desktop builds. Android and WebGL keep StreamingAssets inside the package and would need `UnityWebRequest` or `TextAsset`s.

## Levels

| # | Level | Teaches |
|---|---|---|
| 1 | Delivery | `MOVE`, `GRAB`, `DROP` |
| 2 | Shift Work | Loops with `JMP` |
| 3 | Two Lanes | Two robots running in parallel |
| 4 | Crossroads | Collisions; staggering with `WAIT` |
| 5 | Handoff | Coordinating by timing |
| 6 | Rush Hour | Arrival times vary, so timing breaks: `SIGNAL`/`AWAIT` |
| 7 | Ping-Pong | Two-way signalling; priming a signal to avoid deadlock |
| 8 | One-Lane Bridge | `LOCK`/`UNLOCK` |
| 9 | Sorting Office | Branching with `JIF` |

## Next steps

- Real code editor (UI Toolkit) with syntax colours, a running-line marker and squiggles from `Diagnostic` line, column and length. The greybox uses a plain IMGUI text box.
- Debugger: per-robot swimlanes, plus a wait-graph overlay from `Failure.WaitGraph`.
- More levels: tool shortage (lock ordering), bounded buffers, pipelines.
