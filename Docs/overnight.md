# Overnight work

Working through `~/.cache/xanadu/scratch/overnight/tasks.md` on `claude/rate-mods`, going on from 729025ec. This section is for
resuming from cold.

> **From the user, 2026-12-24 06:30:** commit straight onto `claude/rate-mods` and make no other branches. Still no pushing and no
> merging into main. The task about behaviour and finding the way is dropped as too game dependent, so the list ends at 10, "If there
> is night left". Keep the engine parts general: a game's own needs belong in the game.

## Where it stands

- **Task 1, the fixed step:** measured (below), designed, being built.
  - Done: `SpineWorldHash` (a world's state as a number a part), `Slang/Tests/WorldRuns.cs` (one world, same input, any frame times),
    `ScenesRepeatTests` (by hand: `XANADU_SCENE=learn.physics dotnet test Slang/Tests --filter FullyQualifiedName~ScenesRepeat`, 10 s).
  - Done: `FixedStep` (`XSlang/Frames/FrameClock.cs`, `Slang/Spine/SpineStepCode.cs`, `Spine/SpineStepRounds.cs`), events by step, `GameClock`.
  - Done: spawn ids by thread number and playback in id order (`SpineEntityCode`, `SpinePlaybackOrder`), so thread timing decides nothing.
  - Done: a step that lacks room for ids, events or an index holds the world before it begins and runs once there is room
    (`SpineRoomAhead`, `SPINE_PB_AGAIN`). A held world takes no uploads; the runner keeps each frame until it is known to have run
    whole and records the missed ones again (`SpineKeptFrames`).
  - `WorldRepeatGpuTests` (spawning from many threads, and a growing world) matches over repeated runs, frame rates and copies.
  - Known limits: a loop that sends events counts as 4 a thread when room is asked for; a `float` sum over threads (`+=`) rounds in
    thread order, so a repeatable game sums whole numbers; a snapshot taken while the GPU is held is of half a frame (still to fix).
  - Done: `engine.input` on the step. `[EachClock]` on a singleton or event gives the steps and the frame one each; a module's
    `BeforeSteps()` runs once a frame ahead of the steps, `BeforeStep()` before each. Presses, releases and moves wait for the
    step their time falls in (`StepInputGpuTests`); what is pressed while `GameClock.paused` is only the frame's.
  - Slang tests, in six parts two at a time (`overnight-work/sweep.sh`, under five minutes): all passed before the input change. A
    device loss in one test fails the rest of its part, so read the first failure and `journalctl -k | grep Xid`. `XSlang/Tests`
    and `Tests/` have not been run since the fixed step.
  - Next, in order: physics and touch one step a `FixedStep` (their `Room`/`roomAfter`/`wait` and time-lost code goes), particles,
    `EmitAfter`, snapshots of a held world, `ScenesRepeatTests` on `learn/physics` over 20 runs, demo, docs, bench, full tests, commit.

## Task 1: what was measured before

`learn/physics`, the same grab, throw and two balls, compared after 1 s with a run at 240 fps:
- 240 fps again: positions the same; only working memory differs (which row a body or joint got).
- 60, 30, uneven fps, stalls, three copies: positions, rotations and speeds all differ. Nothing matched, 0 of 16 runs.
- So frame times alone change the outcome: one search for contacts covers all of a frame's steps, and input lands a frame at a time.

## Task 1: the design

- `void FixedStep()` is a list beside `Frame()`, 240 times a second (`[Rate(120)]` changes it). Its steps come first in a frame, then the
  engine's `BeforeFrame`s, then `Frame`. Engine modules may have a `BeforeStep()`.
- The CPU records the step's calls once a round; the GPU owns the time left over and decides if a round's step is due. A frame
  records at most 16 rounds; what is owed waits for the next frames, and past a second it is dropped and counted.
- In a step `time` and `dt` are the game's; in `Frame` they are the real ones.
- An event sent in a step is seen by later systems of the same step, and by `Frame`, which sees those of all the frame's steps.
- A singleton or event marked `[EachClock]` (input's) has one value for steps and one for frames.
- A table that is too small holds the world, as a full pool does, and the step that found out runs again once there is room.
- Ids and rows no longer depend on which thread was first.
