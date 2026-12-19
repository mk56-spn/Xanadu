using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// <see cref="ISpineWorld"/>: holds the <see cref="GpuBridgeChannel"/> and the active <see cref="SpineRunner"/>, and
/// swaps plans in live.
/// </summary>
internal sealed class SpineHost(GraphicsDevice device, Func<(long Current, long Finished)>? gpuFrames = null) : ISpineWorld
{
    private readonly GraphicsDevice _device = device;
    private readonly GpuBridgeChannel _channel = new();
    private SpineRunner? _runner;
    private SpinePlan? _plan;
    private SpineFontStrip? _font;
    private bool _fontSent;
    private readonly HashSet<Texture> _sampled = [];
    private readonly SpineComponentWrites _writes = new();
    private readonly SpineDataFiles _files = new();
    // Old runners, carries, snapshots and resized BDA/bindless resources wait until their GPU fences signal.
    private readonly SpineRetire _retire = new(device, gpuFrames);
    private SpineSnapshots? _snapshotsField;
    private SpineSnapshots Snapshots => _snapshotsField ??= new(device, _retire);
    private SpineClock _lastClock;

    /// <summary>The sole CPU-&gt;GPU / GPU-&gt;CPU bridge interface exposed to CPU ECS systems.</summary>
    public IGpuBridge Bridge => _channel;

    /// <summary>True when a compiled <see cref="SpinePlan"/> is currently loaded.</summary>
    public bool Active => _runner is not null;

    /// <summary>The font text draws with (<c>engine.text</c>), uploaded to each world this host loads.</summary>
    public SpineFontStrip? Font
    {
        get => _font;
        set
        {
            _font = value;
            _fontSent = false;
        }
    }

    /// <summary>Why the last <see cref="Boot"/> left no world, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Where the loaded world lives on the device, for a reader on the GPU; null with no world.</summary>
    public SpineWorldView? World => _runner?.View();

    public SpineWorldGauges? Gauges => _runner?.Gauges;

    public SpineWorldInspection? Inspection => _runner?.Inspection;

    public void Inspect(bool active, int selectedArchetype = -1) => _runner?.Inspect(active, selectedArchetype);

    /// <summary>
    /// The host's one world: compiles the engine plan and loads it. A compile error leaves no world and says why in
    /// <see cref="Problem"/>, so the app (and the shader IDE that fixes it) still starts.
    /// </summary>
    public void Boot(string spineRoot)
    {
        try
        {
            LoadEngine(spineRoot);
            Problem = null;
        }
        catch (Exception e)
        {
            Problem = e.Message;
            Console.Error.WriteLine($"spine: no world: {e.Message}");
        }
    }

    public string? Kept { get; private set; }

    public string? RestoreNote { get; private set; }

    /// <summary>Loads or replaces the active <see cref="SpinePlan"/> (hot-reloadable), keeping what it can of the world when asked.</summary>
    public void Load(SpinePlan plan, bool keep = false)
    {
        Loads++;
        RestoreNote = null;
        SpineRunner? old = _runner;
        SpineCarry? carry = keep ? old?.TakeCarry() : null;
        carry?.Follow(plan);
        Kept = carry?.Says(plan);
        // A runner that never ran hands on what it was keeping, and retires; one that ran retires after its carry frame completes.
        if (carry?.Owner != old)
            _retire.Defer(old);
        _runner = null;
        _plan = plan;
        if (carry is null)
            _lastClock = default;
        try
        {
            _runner = new SpineRunner(_device, plan, _channel, _retire, carry);
        }
        catch
        {
            // The new world couldn't be made (out of VRAM): drop what was kept for it and leave no world.
            carry?.Dispose();
            _plan = null;
            _channel.PublishTextureIndex(SpineFontStrip.Texture, 0u);
            _fontSent = false;
            throw;
        }
        _writes.Use(plan);
        IReadOnlySet<string> filled = _files.Load(plan, _channel, carry?.Source);
        if (carry is not null)
            carry.Filled = filled;
        // The old world's font went with it: nothing reads its index until the new one is published.
        _channel.PublishTextureIndex(SpineFontStrip.Texture, 0u);
        _fontSent = false;
    }

    /// <summary>Compiles XSlang sources + transitive <c>use</c> modules and swaps them in live.</summary>
    public SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs)
    {
        SpinePlan plan = SpineModules.CompileWithImports(files, moduleDirs);
        Load(plan);
        return plan;
    }

    /// <summary>Compiles and loads the full Xanadu engine Spine (ui2d, canvas, particles, timeline, rig) and the looks the menus' and the shader IDE's materials draw with.</summary>
    private SpinePlan LoadEngine(string spineRoot)
    {
        const string engineEntry = """
            use ui.ui2d;
            use ui.ui2d_panel;
            use ui.canvas;
            use engine.particles;
            use engine.timeline;
            use engine.rig;
            use game.note_background;
            use game.sdf;
            use ui.frosted_glass;
            use ui.board_grid;
            use ui.run_toggle;
            use ui.colour_hue;
            use ui.colour_square;
            use editor.data_plot;
            use editor.perf_lanes;
            use editor.graph_board;
            """;
        // The engine world's steps are many and UI-sized: runs of them are fused, each one dispatch (SpineFusedCodegen).
        SpinePlan plan = SpineModules.CompileWithImports([("engine_spine.xs", engineEntry)], [spineRoot], instrumentation: null, fuse: true);
        Load(plan);
        return plan;
    }

    public SpineValue Value(string component) => _writes.Value(component);

    public string? LookOf(string module) => _writes.LookOf(module);

    public bool IsTag(string kind) => _writes.IsTag(kind);

    public void ReserveSceneScratch(int words) => _runner?.ReserveSceneScratch(words);

    public void SendRows(string inbox, ReadOnlySpan<byte> rows)
    {
        if (_plan is null)
            return;
        foreach (SpineInboxSlot slot in _plan.Inboxes)
        {
            if (slot.Name != inbox)
                continue;
            int count = rows.Length / slot.Stride;
            rows[..(count * slot.Stride)].CopyTo(_channel.WriteRows(inbox, count, slot.Stride));
            return;
        }
    }

    public int Loads { get; private set; }

    public void Add(int entity, string kind, ReadOnlySpan<byte> bytes) => _writes.Add(entity, kind, bytes);

    public void Add(int entity, SpineValue value) => _writes.Add(entity, value);

    public void Remove(int entity, string kind) => _writes.Remove(entity, kind);

    public uint Sampled(Texture texture, bool layers = false)
    {
        // Ask the device layer directly: it caches per VkImage and invalidates on DestroyImage, avoiding stale
        // handle reuse when SDL frees and reallocates an SDL_GPUTexture at the same heap address.
        uint index = layers ? DeviceLayer.BindlessSampledArray(texture) : DeviceLayer.BindlessSampled(texture);
        if (index == 0u)
            return 0u;
        _sampled.Add(texture);
        return index;
    }

    public void Retire(IDisposable? resource) => _retire.Defer(resource);

    /// <summary>Executes one Spine frame if a plan is loaded.</summary>
    public void RunFrame(
        CommandBuffer cmd,
        Texture target,
        long run,
        long finishedRun,
        SpineClock clock,
        DebugStepCut? cut = null,
        bool over = false)
    {
        foreach (Texture texture in _sampled)
            DeviceLayer.BindlessReady(cmd, texture);
        _sampled.Clear();
        if (_runner is null)
            return;
        SendFont();
        _writes.Send(_channel);
        _retire.Step();
        if (_runner.Settled)
            Snapshots.Service(_runner, cmd, run, _lastClock, _files.Fills());
        else if (_runner.CanSnapshotNow)
            Snapshots.ServiceNow(_runner, cmd, run, _lastClock, _files.Fills());
        _runner.SeeThrough = SeeThrough;
        _runner.RunFrame(cmd, target, run, finishedRun, clock, cut, over);
        _lastClock = clock;
        _files.Ran();
        _files.Collect(_channel);
    }

    public void Listen(long finishedRun)
    {
        _retire.Step();
        _runner?.Listen(finishedRun);
        Snapshots.Listen(finishedRun);
        _files.Collect(_channel);
    }

    public void Snapshot(int slot, bool spill = false, bool now = false) => Snapshots.Request(slot, spill, now);

    public void Spill(int slot) => Snapshots.Spill(slot);

    public void Forget(int slot) => Snapshots.Forget(slot);

    public bool Settled => _runner?.Settled == true;
    public bool SeeThrough { get; set; }

    public bool HasSnapshot(int slot) => Snapshots.Has(slot);

    public SpineSnapshotInfo? SnapshotInfo(int slot) => Snapshots.Info(slot);

    public bool ExportSnapshot(int slot, out SpineBackup? backup) => Snapshots.TryExport(slot, out backup);

    public bool ImportSnapshot(int slot, SpineBackup backup)
    {
        Snapshots.Install(slot, backup, out _);
        return true;
    }

    public bool Restore(int slot)
    {
        RestoreNote = null;
        if (_runner is null || _plan is null || !Snapshots.TryGet(slot, out SpineSnapshot? device, out SpineSnapshotImage? image, out IReadOnlyDictionary<string, int> fills))
            return false;
        IReadOnlySet<string> refill = _files.Refill(_plan, _channel, fills);
        if (device is not null)
        {
            device.Retain();
            RestoreNote = _runner.Restore(device, refill);
            return true;
        }
        if (image is not null)
        {
            SpineSnapshot materialized = _runner.Materialize(image);
            RestoreNote = _runner.Restore(materialized, refill);
            return true;
        }
        return false;
    }

    public int SaveBuffers() => _files.Save(_plan, _channel);

    public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => _files.TakeSaved();

    private void SendFont()
    {
        if (_font is not { } font)
            return;
        if (!_fontSent)
        {
            _channel.SetTexture(SpineFontStrip.Texture, 0, font.Rgba, font.Width, font.Height);
            _fontSent = true;
        }
        uint index = _channel.TextureIndex(SpineFontStrip.Texture);
        _channel.SetScalar(SpineFontStrip.Scalar, in index);
    }

    public void Dispose()
    {
        _device.Wait();
        _runner?.Dispose();
        _runner = null;
        _snapshotsField?.Dispose();
        _retire.Dispose();
    }
}
