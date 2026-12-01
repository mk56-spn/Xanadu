# Slang test speed

`dotnet test Slang/Tests` used to take about 4 minutes; the C# suites take seconds. Fixed 2026-12-01.

## Measured (2026-12-01, 16 cores, `XANADU_SLANG_SESSIONS=8` from `TestSessions.cs`)

| Metric | Before | After (cold) | After (warm) |
|---|---:|---:|---:|
| Full `dotnet test Slang/Tests` (788 tests) | 3 m 53 s | **1 m 18 s** | **8 s** |
| Summed test time (NUnit parallel) | 1080 s | **353 s** | — |
| `Engine/canvas` compile (cold) | 19 s | **2.0 s** | — |
| `Lab/scene_room` compile | 6.2 s | **2.2 s** | — |
| `Lab/bvh_march` compile (17 passes) | 3.9 s | **1.8 s** | — |

## What was fixed

1. **Single canonical precompiled library + SPIR-V binding remapping (`SpirvBindings.cs`).**
   `stage.slang` and `[Global]` buffers compile once with fixed canonical bindings (no per-stage `#define`s), and
   `SpirvBindings.Remap` rewrites `OpDecorate` `DescriptorSet`/`Binding` in-place per stage. Every stage (fragment,
   vertex, `[Pass]`, `[Pixels]`, `[Draw]`) shares one precompiled library, and image/sampler placement no longer
   triggers a second Slang compile.
2. **Single-pass pointer compilation (`SpirvListAccess.cs`).**
   `List<T>` is unconditionally `Ptr<T>` in `xanadu.store`. Graph stages compile once directly in pointer mode and
   `SpirvListAccess.Scan` reads touched lists and read/write accesses from SPIR-V (including through nested `[Block]`
   structs); `fragment` emits dead-code-eliminated `namespace xanaduLayout` declarations for `BufferBytes`/`BufferLayouts`.
3. **Multi-entry-point batch compilation (`SlangNative.CompileEntries`, `SlangBatch.cs`, `SlangShaders.Batch.cs`).**
   All `[Pass]` compute passes, `[Pixels]` passes, non-mesh `[Draw]` vertices, and `shade` + shaded `[Draw]` fragments
   (on image-free graphs) share one Slang parse and type-check per stage.
4. **Parallel module DAG build & lock-free module lookup (`SlangModules.cs`, `SlangShaders.cs`).**
   Modules build in parallel dependency waves and `ModuleFolders` uses `ConcurrentDictionary<string, Lazy<string?>>`.
5. **Early refusal & persistent test cache (`SlangCopies.SourceRefusal`, `ShippedLibrary.RunCache`, `PrecompiledLibraryTests`).**
   `CopiedFormCompiles` skips graph and gridded-deform stacks before invoking Slang; `ShippedLibrary.RunCache` persists
   at `/tmp/xanadu-slang-test-cache` (~198 MB, keyed by compiler version + full library hash + flags + source; pass
   `XANADU_SLANG_NOCACHE=1` for a fresh run); `EveryEffectCompilesTheSameAgainstTheModules` stamps its verification by
   compiler version, library sources, and precompiled SPIR-V.

## Watch out

- `/tmp` has a 6280 MB per-user quota. Check `quota -s` before trusting a red run.
- Timing a test with `--logger "trx;LogFileName=t.trx"` gives per-test durations; parse `duration="h:m:s"`.
