using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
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

    /// <summary>How full the loaded world's caps are, read back a few frames late; null before any came back.</summary>
    SpineWorldGauges? Gauges { get; }

    /// <summary>Latest async inspection snapshot while <see cref="Inspect"/> is active; null otherwise.</summary>
    SpineWorldInspection? Inspection { get; }

    /// <summary>Enables or disables throttled async readback for F3's GPU tab (zero cost when off).</summary>
    void Inspect(bool active, int selectedArchetype = -1);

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
    /// The component a look the loaded plan draws reads (or, reading none, the tag it draws), when module
    /// <paramref name="module"/> (such as <c>game.note_background</c>) declares it; null when the plan has no look of
    /// that module's, or no plan is loaded.
    /// </summary>
    string? LookOf(string module);

    /// <summary>Whether <paramref name="kind"/> is a tag of the loaded plan (it holds no value).</summary>
    bool IsTag(string kind);

    /// <summary>
    /// Makes room in the plan's scene scratch buffer for <paramref name="words"/> words (at least what the scene
    /// operations asked for), at the next frame; no-op when the plan has no scene. The scratch holds scene staging,
    /// maps and offsets from the scene's own size, not a fixed cap.
    /// </summary>
    void ReserveSceneScratch(int words);

    /// <summary>
    /// Sends <paramref name="rows"/> as this frame's rows of the loaded plan's inbox <paramref name="inbox"/>, cut at its
    /// row size; nothing when the plan has no such inbox. For bytes already laid out as the plan reads them that the CPU
    /// holds no type for: a material's lists, sent to its look's inboxes of the same names.
    /// </summary>
    void SendRows(string inbox, ReadOnlySpan<byte> rows);

    /// <summary>Adds a <see cref="Value"/>'s component, or sets the fields it set when the entity has it.</summary>
    void Add(int entity, SpineValue value);

    /// <summary>Removes a component or tag from <paramref name="entity"/> at the next frame.</summary>
    void Remove(int entity, string kind);

    /// <summary>
    /// Saves each <c>pool Buffer … { file: "name" }</c> of the loaded plan to its shader data file: the GPU's bytes are
    /// asked for now and written once they come back, a few frames on (<see cref="TakeBufferSaves"/>). Loading a plan
    /// fills them from those files. Returns how many buffers will be saved.
    /// </summary>
    int SaveBuffers();

    /// <summary>The saves <see cref="SaveBuffers"/> asked for that finished since the last call, each with its problem or none.</summary>
    IReadOnlyList<SpineBufferSave> TakeBufferSaves();

    /// <summary>
    /// Loads or replaces the plan (hot reload), its file-backed buffers filled from their files. The old world goes with
    /// it, unless <paramref name="keep"/>: then the new plan keeps what it can of it on its first frame (its entities when
    /// the components are laid out alike, its lists and buffers by name and type) and <see cref="Kept"/> says what.
    /// </summary>
    void Load(SpinePlan plan, bool keep = false);

    /// <summary>What the last <see cref="Load"/> kept of the world it replaced; null when it kept nothing.</summary>
    string? Kept { get; }

    /// <summary>
    /// Keeps the world as the last frame left it in slot <paramref name="slot"/>, in device memory, at the next
    /// <see cref="RunFrame"/> (Docs/xslang/spine.md §12.3, Docs/engine.md step 6). A slot outlives plan swaps; taking it
    /// again replaces it. With <paramref name="spill"/>, the snapshot is also read back into host memory asynchronously
    /// (compressed) and its device buffers freed once the readback is done; <see cref="SnapshotInfo"/> says when. With
    /// <paramref name="now"/>, the snapshot is taken before a pending restore on the next frame (the world as it stands now).
    /// </summary>
    void Snapshot(int slot, bool spill = false, bool now = false);

    /// <summary>Asks for slot <paramref name="slot"/>'s device snapshot to be spilled to host memory at the next frame.</summary>
    void Spill(int slot);

    /// <summary>What <paramref name="slot"/> holds and where; null when it holds no snapshot.</summary>
    SpineSnapshotInfo? SnapshotInfo(int slot);

    /// <summary>The world in slot <paramref name="slot"/> as portable backup bytes, once it is in RAM; false when it is not.</summary>
    bool ExportSnapshot(int slot, out SpineBackup? backup);

    /// <summary>Installs backup bytes as an in-RAM snapshot in slot <paramref name="slot"/> (replacing what was there), ready to <see cref="Restore"/>.</summary>
    bool ImportSnapshot(int slot, SpineBackup backup);

    /// <summary>
    /// Whether the last frame left a whole world to snapshot: false from a load or a restore until a frame has run on it.
    /// </summary>
    bool Settled { get; }

    /// <summary>Whether the final frame starts clear (see-through) rather than black: a world drawn over other pictures.</summary>
    bool SeeThrough { get; set; }

    /// <summary>Lets go of slot <paramref name="slot"/>'s snapshot and its device memory, if it holds one.</summary>
    void Forget(int slot);

    /// <summary>Whether slot <paramref name="slot"/> holds a snapshot.</summary>
    bool HasSnapshot(int slot);

    /// <summary>
    /// Puts slot <paramref name="slot"/>'s snapshot back at the next <see cref="RunFrame"/>, carried by name when it came
    /// from another plan; false when the slot is empty or no plan is loaded. The scalars stay as the CPU set them.
    /// </summary>
    bool Restore(int slot);

    /// <summary>
    /// What the last <see cref="Restore"/> could not bring back (kept surface pools that started clear because the code
    /// changed their name, format or declaration), or null when it brought everything back.
    /// </summary>
    string? RestoreNote { get; }

    /// <summary>Compiles sources and the modules they <c>use</c> from <paramref name="moduleDirs"/>, and loads the plan.</summary>
    SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs);

    /// <summary>
    /// Records one frame of the loaded plan into <paramref name="cmd"/>, drawing into <paramref name="target"/>; nothing
    /// with no plan. <paramref name="run"/> numbers the frames recorded, going up for as long as the world lives: what
    /// this one copies out is read once <paramref name="finishedRun"/>, the newest the GPU is done with (-1 before any),
    /// reaches it. <paramref name="clock"/> is what the program sees. Throws <see cref="SpineWorldFullException"/> when a
    /// frame read back says a cap was passed.
    /// </summary>
    void RunFrame(CommandBuffer cmd, Texture target, long run, long finishedRun, SpineClock clock,
        DebugStepCut? cut = null, bool over = false);

    /// <summary>
    /// Reads back what frames up to <paramref name="finishedRun"/> copied out, without running one: a world held still
    /// is still looked at. Throws as <see cref="RunFrame"/> does.
    /// </summary>
    void Listen(long finishedRun);

    /// <summary>Defers disposal of a GPU resource referenced by bindless shaders until in-flight frames finish.</summary>
    void Retire(IDisposable? resource);
}

/// <summary>A frame's clock as a program sees it: <c>frameIndex</c>, <c>time</c>, <c>dt</c> and <c>beat</c>.</summary>
public readonly record struct SpineClock(uint Frame, float Time, float Dt, float Beat);

/// <summary>Where a snapshot slot lives and how big it is: in host RAM (compressed bytes) or still on the device (raw bytes).</summary>
public readonly record struct SpineSnapshotInfo(bool InRam, bool Spilling, long Bytes, long RawBytes, SpineClock Clock);

/// <summary>Makes Spine worlds.</summary>
public static class SpineWorlds
{
    /// <summary>An empty world on <paramref name="device"/>: load a plan, or <see cref="ISpineWorld.Boot"/> the engine's.</summary>
    public static ISpineWorld Create(GraphicsDevice device, Func<(long Current, long Finished)>? gpuFrames = null) =>
        new SpineHost(device, gpuFrames);
}
