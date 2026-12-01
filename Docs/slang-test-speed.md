# Slang test speed

`dotnet test Slang/Tests` takes about 4 minutes; the C# suites take seconds. The user asked (2026-12-01) for it to
be fixed. This note is what one session measured before handing it over; nothing has been changed yet.

## Measured (2026-12-01, 16 cores, `XANADU_SLANG_SESSIONS=8` from `TestSessions.cs`)

Whole run: 788 tests, 3 m 53 s wall, 1080 s summed test time (NUnit parallel). By test, summed:

| Test | Summed | Where |
|---|---|---|
| `CopiedFormCompiles` (114 cases) | 707 s | `Slang/Tests/SlangCopiesTests.cs` |
| `DocShadersCompile` | 179 s | `Slang/Tests/EachTests.cs` |
| `EveryEffectCompilesTheSameAgainstTheModules` | 75 s | `Slang/Tests/PrecompiledLibraryTests.cs` (NonParallelizable) |
| `Compiles` (ShippedEffectsTests) | 20 s | |
| everything else | under 6 s each | |

`SlangCopiesTests` on its own: 54 s wall, 815 s summed; cases take 19–31 s each under contention, 1.3–2.5 s for the
cheapest. One case on its own (Game/grass): about 9 s cold.

Single compiles, timed from a scratch console app (fresh cache):

- First compile of anything: 2.7 s (session + building the library modules for that define set). Next small
  compiles: 85–105 ms, so loading the precompiled library per request is cheap.
- Game/grass: 2.1 s first (a new define set builds the library modules again, `SlangShaders.ModuleFolder` keys them
  by defines), 0.22 s after.
- Engine/canvas: 12.8 s cold, 4.8 s even with modules built.

## Leads, most promising first

1. **One Slang request per entry point.** `SlangShaders.CompileFresh` / `Arguments` pass one `-entry` per call, so a
   stack with N passes (vertex, fragment, compute) is parsed and checked N times. Slang takes several `-entry/-stage`
   pairs in one request (`spGetEntryPointCode(request, i)` per entry), checking once. Was about to count the calls
   per stack (a temporary log in `RunSlang`) when stopped: do that first to confirm Engine/canvas is many calls.
2. **`CopiedFormCompiles` compiles every stack fully before deciding to ignore it.** 59 of its 114 cases end in
   `Assert.Ignore` from `SlangCopies.Refusal(effect)`; if the refusal can be told from the source or the plan (no
   SPIR-V), those cases cost nothing. It also compiles each stack twice (the effect, then its copied form); the effect
   should come from the run cache if `ShippedEffectsTests` compiled it already, but the order isn't guaranteed.
3. **Library modules built once per define set.** Each distinct define set builds the whole library (~2 s); count
   how many sets a run makes.
4. **Contention.** 8 sessions on 16 cores, each about 200 MB; summed time is 4.6× wall, so check whether more
   sessions (or fewer NUnit workers) changes wall time.
5. **A run cache kept across runs** (`ShippedLibrary.RunCache` is fresh per run on purpose). Keyed by source +
   library hash + compiler version it would make unchanged stacks free, but any library edit recompiles everything,
   so it doesn't help the common case of editing the library. Ask before doing it.

## Watch out

- `/tmp` has a 6280 MB per-user quota; crashed runs leave `/tmp/xanadu-slang-tests-*` (~400 MB each). A full quota
  makes hundreds of tests fail with `unexpected '=>'` in `stage.slang` (the library falls back to unlowered sources).
  Check `quota -s` before trusting a red run.
- Timing a test with `--logger "trx;LogFileName=t.trx"` gives per-test durations; parse `duration="h:m:s"`.
