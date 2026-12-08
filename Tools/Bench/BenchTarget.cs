using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Rendering.Spine;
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
internal sealed class SpineTarget(SpineHost host, SpinePlan plan) : IBenchTarget
{
    private static readonly OutboxId<byte> Laps = new(AutoLaps.List);

    public string Stack => SpineLaps.Stack;

    /// <summary>
    /// What a plan built on ui2d and the world viewer reads from the CPU, when it declares it: tree 0 mounted over the
    /// stage with the pointer off it, and the viewer's view of this same world, so a probe can time the viewer too.
    /// </summary>
    public void Frame()
    {
        if (plan.Inboxes.Any(i => i.Name == SpineCanvasBridge.UiTrees.Name))
            host.Bridge.WriteInbox(SpineCanvasBridge.UiTrees, 1)[0] = new SpineUiTreeMount
            {
                Basis = new Vector4(1f, 0f, 0f, 1f),
                Origin = new Vector4(0f, 0f, -1f, -1f),
                Tint = Vector4.One,
                Clip = new Vector4(0f, 0f, 1920f, 1080f),
                DrawnThisFrame = 1u,
            };
        if (host.World is not { } view || !plan.Scalars.Any(s => s.Name == "viewPresence"))
            return;
        host.Bridge.SetScalar("viewMeta", view.Meta);
        host.Bridge.SetScalar("viewPresence", view.Presence);
        host.Bridge.SetScalar("viewEntities", (uint)view.Entities);
        host.Bridge.SetScalar("viewWords", (uint)view.PresenceWords);
        host.Bridge.SetScalar("viewComponents", (uint)view.Components);
        host.Bridge.SetScalar("viewKinds", (uint)view.Kinds.Count);
        host.Bridge.SetScalar("viewCpuEnd", view.CpuEnd);
        host.Bridge.SetScalar("viewSize", new Vector2(1920f, 1080f));
    }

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
