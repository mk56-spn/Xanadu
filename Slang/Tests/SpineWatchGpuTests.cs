using System.Linq;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What an IDE build watches, on the GPU (Docs/xslang/spine.md §12.4–§12.5): an index past a pool, an outbox or the rows
/// an inbox was sent counts at the author's line in a frame-list build; a look's pixel that indexed out of range is
/// magenta; and the cap gauges count draws and the surface ids the plan's pools claim.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineWatchGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Frames = """
        pool Buffer cells[1] { type: uint, rows: 4 };
        inbox uint asks[8];
        outbox uint answers[2];

        void Frame() { Fill(); }

        [Threads(1)] void Fill(uint i)
        {
            cells[i + 4u] = 1u;
            answers[i + 2u] = asks[i];
        }
        """;

    [Test]
    public void AFrameListBuildChecksPoolsOutboxesAndInboxesByName()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("fill.xs", Frames)], watch: true);
        Assert.That(plan.BoundsSites.Select(s => (s.Label, s.Line)), Is.EqualTo(new[] { ("fill.xs", 9), ("fill.xs", 10), ("fill.xs", 10) }),
            "each site at the author's line, not where lowering put the call's body");
        uint[] words = Run(plan, 3, world => world.Bridge.ReadOutbox(new OutboxId<uint>(SpineBoundsHits.Outbox)).ToArray()).Item1;
        var hits = SpineBoundsHits.Read(plan.BoundsSites, words).Select(h => (h.Site.Line, h.Index)).ToArray();
        Assert.That(hits, Is.EqualTo(new[] { (9, 4u), (10, 2u), (10, 0u) }),
            "the pool's row 4 of 4, the outbox's row 2 of 2, and the inbox's row 0 when the host sent none");
    }

    // Two lanes, each sent two presses a frame; Read indexes one past its own.
    private const string Events = """
        component Lane { uint index; }
        event Press[16] { Entity lane; uint time; }
        singleton Probe { uint sum; }

        void Start() { Make(); }
        void Frame() { Send(); Read(); }

        [Threads(2)] void Make(uint i) { cmd.Spawn(Lane(i)); }
        void Send(Entity e, in Lane l) { cmd.Emit(Press(e, 1u)); cmd.Emit(Press(e, 2u)); }
        void Read(Entity e, in Lane l, Press[] presses)
        {
            Probe.sum += presses[presses.count].time;
        }
        """;

    [Test]
    public void AFrameListBuildChecksAnEntitysEvents()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("events.xs", Events)], watch: true);
        Assert.That(plan.BoundsSites.Select(s => (s.Label, s.Line)), Is.EqualTo(new[] { ("events.xs", 12) }), "the index, at the author's line");
        uint[] words = Run(plan, 3, world => world.Bridge.ReadOutbox(new OutboxId<uint>(SpineBoundsHits.Outbox)).ToArray()).Item1;
        var hits = SpineBoundsHits.Read(plan.BoundsSites, words).Select(h => (h.Site.Line, h.Index)).ToArray();
        Assert.That(hits, Is.EqualTo(new[] { (12, 2u) }), "press 2 of 2");
    }

    [Test]
    public void AFrameListGameBuildChecksNothing() =>
        Assert.That(SpineBackend.CompileFrames([("fill.xs", Frames)]).BoundsSites, Is.Empty);

    [Test]
    public void IdeFrameCompilesWithWatch()
    {
        string frames = System.IO.Path.GetFullPath(System.IO.Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../Assets/Shaders/Frames"));
        string entry = System.IO.Path.Combine(frames, "ide/frame.xs");
        var files = SpineModules.ResolveImports([("ide/frame.xs", System.IO.File.ReadAllText(entry))], frames);
        SpinePlan plan = SpineBackend.CompileFrames(files, watch: true);
        Assert.That(plan.BoundsSites, Is.Not.Empty);
    }

    private const string Paint = """
        pool Surface shown[1] { format: rgba8, size: (4, 4), life: multi_frame };
        pool Buffer cells[1] { type: float, rows: 4 };
        public tag Painted;
        outbox uint4 seen[1];

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            let a = spawn;
            add Painted to a;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to a;
            add Target(shown.claim()) to a;
            state[0] = 1u;
        }

        system paint each fragment px of entity e (in DrawRect d) with Painted {
            uint at = px.uv.x < 0.5 ? 0u : 9u;
            merge float4(cells[at], 0.0, 0.0, 1.0) into e.target;
        }

        system look_back each i < 1 {
            float4 l = sampleSurface(shown.claim(), float2(0.25, 0.5));
            float4 r = sampleSurface(shown.claim(), float2(0.75, 0.5));
            seen[0] = uint4(uint(l.r * 255.0 + 0.5), uint(l.b * 255.0 + 0.5), uint(r.r * 255.0 + 0.5), uint(r.b * 255.0 + 0.5));
        }
        """;

    [Test]
    public void ALooksPixelThatIndexedPastItsPoolIsMagenta()
    {
        SpinePlan plan = SpineBackend.Compile([("paint.xs", Paint)], guardLoops: true);
        Row seen = Run(plan, 4, world => world.Bridge.ReadOutbox(new OutboxId<Row>("seen")).ToArray()).Item1.Single();
        Assert.That((seen.X, seen.Y), Is.EqualTo((0u, 0u)), "the left half read row 0, a zero");
        Assert.That((seen.Z, seen.W), Is.EqualTo((255u, 255u)), "the right half read row 9 of 4: magenta");
    }

    private const string Quads = """
        pool Surface one[1] { format: rgba8, size: (4, 4) };
        pool Surface three[3] { format: rgba8, size: (4, 4) };
        public tag Quad;

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            for (uint k = 0u; k < 5u; k++) {
                let a = spawn;
                add Quad to a;
                add DrawRect(rect: float4(float(k), 0.0, 1.0, 1.0)) to a;
            }
            state[0] = 1u;
        }

        system paint each fragment px of entity e (in DrawRect d) with Quad {
            merge float4(1.0, 0.0, 0.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void TheGaugesCountDrawsAndSurfaceIds()
    {
        SpinePlan plan = SpineBackend.Compile([("quads.xs", Quads)]);
        SpineWorldGauges gauges = Run(plan, 4, _ => 0).Item2!;
        SpineGauge Cap(string name) => gauges.Caps.Single(c => c.Name == name);
        Assert.That((Cap("draws").Used, Cap("draws").Cap), Is.EqualTo((5L, (long)SpinePlan.FirstDraws)), "five quads in one stream");
        Assert.That((Cap("meshlets").Used, Cap("meshlets").Cap), Is.EqualTo((0L, (long)SpinePlan.FirstMeshlets)));
        Assert.That((Cap("surfaces").Used, Cap("surfaces").Cap), Is.EqualTo((4L, SpinePlan.MaxSurfaces - 1L)), "one id for one, three for three");
    }

    private static (T, SpineWorldGauges?) Run<T>(SpinePlan plan, int frames, System.Func<ISpineWorld, T> read) =>
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:watch-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            read(world);
            for (long run = 0; run < frames; run++)
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
            }
            world.Listen(frames - 1);
            return (read(world), world.Gauges);
        });
}
