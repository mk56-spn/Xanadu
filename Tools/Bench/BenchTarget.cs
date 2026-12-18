using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Spine;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Bench;

/// <summary>What a bench runs: where its laps come back and how a swept value is set.</summary>
internal interface IBenchTarget
{
    /// <summary>The laps outbox's newest bytes and the frame they were written in; false until it reports.</summary>
    bool TryLaps(out ReadOnlySpan<byte> laps, out long frame);

    void Set(string name, Vector4 value);

    /// <summary>The name its entries are timed under (<see cref="AutoLaps.Entries"/>).</summary>
    string Stack { get; }

    /// <summary>Feeds what the target reads each frame, before the frame runs.</summary>
    void Frame() { }
}

/// <summary>A shader stack on a canvas item.</summary>
internal sealed class MaterialTarget(CanvasMaterial material, string stack) : IBenchTarget
{
    public string Stack => stack;

    public bool TryLaps(out ReadOnlySpan<byte> laps, out long frame)
    {
        frame = material.Reports.LastFrame;
        return material.Reports.TryGet(AutoLaps.List, out laps);
    }

    public void Set(string name, Vector4 value) => material.Set(name, value);
}

/// <summary>
/// A Spine plan run as the host's world: the bench loads it in place of the engine plan, so it runs every frame and
/// draws over the stage. Swept values are the plan's scalars, written as the type the plan declares them.
/// </summary>
internal sealed class SpineTarget(ISpineWorld host, SpinePlan plan, string? sceneMode = null) : IBenchTarget
{
    private static readonly OutboxId<byte> Laps = new(AutoLaps.List);
    private readonly SceneHostSession? _session = Scene(host, plan, sceneMode);
    private int _frames;

    /// <summary>Frames before the scene operation starts: after the seed frame and inside the bench's warmup.</summary>
    private const int SceneStartFrame = 20;

    public string Stack => SpineLaps.Stack;

    /// <summary>The scene session for a scene probe: an in-memory store, the load probe's generated file, and the session.</summary>
    private static SceneHostSession? Scene(ISpineWorld host, SpinePlan plan, string? mode)
    {
        if (mode is null)
            return null;
        var store = new MemorySceneStore();
        Scenes.Use(store);
        if (mode == "load")
            store.Put(SceneBenchFile.Name, SceneBenchFile.Build());
        var session = new SceneHostSession();
        session.Use(plan);
        return session;
    }

    /// <summary>
    /// What a plan built on ui2d and the world viewer reads from the CPU, when it declares it: tree 0 mounted over the
    /// stage with the pointer off it, and the viewer's view of this same world, so a probe can time the viewer too.
    /// </summary>
    public void Frame()
    {
        if (_session is { } session)
        {
            _frames++;
            if (_frames == SceneStartFrame)
            {
                if (sceneMode == "save")
                    session.Save(1u, SceneBenchFile.Name);
                else
                    session.LoadMainScene(plan, SceneBenchFile.Name);
            }
            session.Frame(plan, host);
            foreach (SceneNotice notice in session.TakeNotices())
                System.Console.WriteLine($"[scene frame {_frames}] {notice.Message}");
        }
        if (plan.Inboxes.Any(i => i.Name == SpineCanvasBridge.UiTrees.Name))
            host.Bridge.WriteInbox(SpineCanvasBridge.UiTrees, 1)[0] = new SpineUiTreeMount
            {
                Basis = new Vector4(1f, 0f, 0f, 1f),
                Origin = new Vector4(0f, 0f, -1f, -1f),
                Tint = Vector4.One,
                Clip = new Vector4(0f, 0f, 1920f, 1080f),
                DrawnThisFrame = 1u,
            };
        if (host.World is not { } view || !plan.Scalars.Any(s => s.Name == "viewMeta"))
            return;
        view.Send(host.Bridge);
        host.Bridge.SetScalar("viewSize", new Vector2(1920f, 1080f));
    }

    /// <summary>The player's input, for a plan that uses <c>engine.input</c>: the window is the stage, its target.</summary>
    public void Play(MoonWorks.Input.Inputs inputs) =>
        SpineInput.Send(host.Bridge, inputs, new Vector2(inputs.Mouse.X, inputs.Mouse.Y), keys: true, buttons: true);

    public bool TryLaps(out ReadOnlySpan<byte> laps, out long frame)
    {
        frame = host.Bridge.OutboxFrame;
        laps = host.Bridge.ReadOutbox(Laps);
        return frame >= 0 && laps.Length > 0;
    }

    public void Set(string name, Vector4 value)
    {
        SpineScalarSlot slot = plan.Scalars.FirstOrDefault(s => s.Name == name)
            ?? throw new BenchSpecException($"the plan has no scalar \"{name}\"");
        bool whole = slot.Type.StartsWith("uint", StringComparison.Ordinal) || slot.Type.StartsWith("int", StringComparison.Ordinal);
        // A whole-number scalar is written as its bits, carried in a float of the same size.
        float Word(float v) => whole ? BitConverter.UInt32BitsToSingle((uint)(int)MathF.Round(v)) : v;
        var bits = new Vector4(Word(value.X), Word(value.Y), Word(value.Z), Word(value.W));
        switch (Math.Clamp(slot.Size / 4, 1, 4))
        {
            case 1: host.Bridge.SetScalar(name, bits.X); break;
            case 2: host.Bridge.SetScalar(name, new Vector2(bits.X, bits.Y)); break;
            case 3: host.Bridge.SetScalar(name, new Vector3(bits.X, bits.Y, bits.Z)); break;
            default: host.Bridge.SetScalar(name, bits); break;
        }
    }
}
