using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A GPU world and the CPU's whole part in it: the one way into the Spine's runtime (Docs/xslang/spine.md §11). It
/// loads a compiled plan, takes what the CPU sends through <see cref="Bridge"/>, and records a frame's passes. Make one
/// with <see cref="SpineWorlds.Create"/>.
/// </summary>
public interface ISpineWorld : IDisposable
{
    /// <summary>What CPU systems send to the world and read back from it.</summary>
    IGpuBridge Bridge { get; }

    /// <summary>True when a plan is loaded.</summary>
    bool Active { get; }

    /// <summary>How many plans this world has loaded: a new number means a new plan and an empty world, so whatever
    /// the CPU sent the old one has to go up again.</summary>
    int Loads { get; }

    /// <summary>Why the last <see cref="Boot"/> left no world, or null.</summary>
    string? Problem { get; }

    /// <summary>Where the loaded world lives on the device, for a reader on the GPU; null with no world.</summary>
    SpineWorldView? World { get; }

    /// <summary>The font text draws with (<c>engine.text</c>), uploaded to each plan this world loads.</summary>
    SpineFontStrip? Font { get; set; }

    /// <summary>
    /// A texture this frame samples by bindless index (a canvas texture, the glyph pages as a 2D array when
    /// <paramref name="layers"/>): its index, 0 with no bindless table. The next <see cref="RunFrame"/> readies it for
    /// sampling before its passes, so ask again each frame it is read.
    /// </summary>
    uint Sampled(Texture texture, bool layers = false);

    /// <summary>
    /// The host's world: compiles the engine plan from <paramref name="spineRoot"/> and loads it. A compile error
    /// leaves no world and says why in <see cref="Problem"/>, so the app (and the shader IDE that fixes it) still starts.
    /// </summary>
    void Boot(string spineRoot);

    /// <summary>
    /// A blank value of <paramref name="component"/>, laid out as the loaded plan's rows are, to write by field name.
    /// Throws with no plan, or when the plan has no such component.
    /// </summary>
    SpineValue Value(string component);

    /// <summary>
    /// Adds <paramref name="kind"/> to <paramref name="entity"/> at the next frame, or sets its value when it has it: a
    /// component's row bytes (whole words, at most its size, the rest zero), or no bytes for a tag. Throws with no plan,
    /// or when the plan has no such kind. A new plan forgets what waits, and starts its world empty.
    /// </summary>
    void Add(int entity, string kind, ReadOnlySpan<byte> bytes);

    /// <summary>
    /// The look the loaded plan draws for module <paramref name="module"/> (such as <c>game.note_background</c>), when
    /// that module declares what it is keyed by; null when the plan has no look of that module's, or no plan is loaded.
    /// </summary>
    SpineLook? LookOf(string module);

    /// <summary>Adds a <see cref="Value"/>'s component, or sets the fields it set when the entity has it.</summary>
    void Add(int entity, SpineValue value);

    /// <summary>Removes a component or tag from <paramref name="entity"/> at the next frame.</summary>
    void Remove(int entity, string kind);

    /// <summary>Loads or replaces the plan (hot reload): the old world goes with it.</summary>
    void Load(SpinePlan plan);

    /// <summary>Compiles sources and the modules they <c>use</c> from <paramref name="moduleDirs"/>, and loads the plan.</summary>
    SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs);

    /// <summary>
    /// Records one frame of the loaded plan into <paramref name="cmd"/>, drawing into <paramref name="target"/>; nothing
    /// with no plan. Throws <see cref="SpineWorldFullException"/> when a frame read back says a cap was passed.
    /// </summary>
    void RunFrame(CommandBuffer cmd, Texture target, long frameIndex, long newestCompletedFrame, float time, float dt,
        float beat, DebugStepCut? cut = null, bool over = false);
}

/// <summary>
/// A module's look: the component it reads first, or the tag it is keyed by (<paramref name="IsTag"/>, holding no
/// value). One <paramref name="OverRecording"/> paints over an item's recorded primitives; the rest paint a quad in
/// place of them.
/// </summary>
public sealed record SpineLook(string Kind, bool IsTag, bool OverRecording);

/// <summary>Makes Spine worlds.</summary>
public static class SpineWorlds
{
    /// <summary>An empty world on <paramref name="device"/>: load a plan, or <see cref="ISpineWorld.Boot"/> the engine's.</summary>
    public static ISpineWorld Create(GraphicsDevice device) => new SpineHost(device);
}
