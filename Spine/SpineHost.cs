using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// <see cref="ISpineWorld"/>: holds the <see cref="GpuBridgeChannel"/> and the active <see cref="SpineRunner"/>, and
/// swaps plans in live.
/// </summary>
internal sealed class SpineHost(GraphicsDevice device) : ISpineWorld
{
    private readonly GraphicsDevice _device = device;
    private readonly GpuBridgeChannel _channel = new();
    private SpineRunner? _runner;
    private SpinePlan? _plan;
    private SpineFontStrip? _font;
    private bool _fontSent;
    private readonly Dictionary<nint, uint> _indices = [];
    private readonly HashSet<Texture> _sampled = [];
    private readonly SpineComponentWrites _writes = new();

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

    /// <summary>Loads or replaces the active <see cref="SpinePlan"/> (hot-reloadable).</summary>
    public void Load(SpinePlan plan)
    {
        Loads++;
        _runner?.Dispose();
        _runner = new SpineRunner(_device, plan, _channel);
        _plan = plan;
        _writes.Use(plan);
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
            use ui2d;
            use ui2d_panel;
            use engine.canvas;
            use engine.canvas.frag;
            use engine.particles;
            use engine.particles.frag;
            use engine.timeline;
            use engine.timeline.frag;
            use engine.rig;
            use engine.rig.frag;
            use game.note_background;
            use game.note_background.frag;
            use game.sdf;
            use game.sdf.frag;
            use ui.frosted_glass;
            use ui.frosted_glass.frag;
            use ui.board_grid;
            use ui.board_grid.frag;
            use ui.run_toggle;
            use ui.run_toggle.frag;
            use ui.colour_hue;
            use ui.colour_hue.frag;
            use ui.colour_square;
            use ui.colour_square.frag;
            use editor.data_plot;
            use editor.data_plot.frag;
            use editor.perf_lanes;
            use editor.perf_lanes.frag;
            use editor.graph_board;
            use editor.graph_board.frag;
            """;
        return LoadSources([("engine_spine.xs", engineEntry)], spineRoot);
    }

    public SpineValue Value(string component) => _writes.Value(component);

    public string? LookOf(string module) => _writes.LookOf(module);

    public bool IsTag(string kind) => _writes.IsTag(kind);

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
        if (!_indices.TryGetValue(texture.Handle, out uint index))
        {
            index = layers ? DeviceLayer.BindlessSampledArray(texture) : DeviceLayer.BindlessSampled(texture);
            if (index == 0u)
                return 0u;
            _indices[texture.Handle] = index;
        }

        _sampled.Add(texture);
        return index;
    }

    /// <summary>Executes one Spine frame if a plan is loaded.</summary>
    public void RunFrame(
        CommandBuffer cmd,
        Texture target,
        long frameIndex,
        long newestCompletedFrame,
        float time,
        float dt,
        float beat,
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
        _runner.RunFrame(cmd, target, frameIndex, newestCompletedFrame, time, dt, beat, cut, over);
    }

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
        _runner?.Dispose();
        _runner = null;
    }
}
