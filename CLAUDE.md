# Lockstep

A Unity concurrency puzzle game. The rules spec is `docs/RULES.md`: keep it in sync with any rule change.

## Conventions
- `Assets/Lockstep.Sim` must never reference UnityEngine (its asmdef has `noEngineReferences`). It has to stay deterministic: no `System.Random`, no `string.GetHashCode`, no float maths in rules, no dictionary iteration order that affects results. Use `XorShift`.
- `Assets/Lockstep.Playback` also has no UnityEngine references, so playback logic stays testable with `dotnet test`. Keep `Assets/Lockstep.View` thin: drawing and input only.
- Write C# 9 targeting netstandard2.1, because that's what Unity 6 supports. That means no file-scoped namespaces, records, `init` or `required`.
- Tests in `Assets/Tests/EditMode` must also build outside Unity. Use only NUnit 3 `Assert.That` and no UnityEngine.
- Every level in `Assets/Levels/<id>.txt` needs a passing reference solution at `Assets/Tests/EditMode/Solutions/<id>.lks`. `LevelTests` checks it against 25 hidden seeds.

## Commands
- Tests: `dotnet test Tools/Lockstep.Sim.Tests`
- Play a level: `dotnet run --project Tools/Lockstep.Cli -- run <level.txt> <solution.lks> --trace`
