using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Debug;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// F3's GPU tab (Docs/xslang/spine.md §8.7): the world viewer plan (<c>engine.world_view</c>) in a host of its own,
/// drawing the host world's entities, grouped by archetype, into a texture F3 shows. It hands the viewer where that
/// world lives on the device and how it is laid out (<see cref="SpineWorldView"/>), its kind names, the pointer and the
/// debug palette. None of the world comes back to the CPU. It runs only while its tab is up.
/// </summary>
internal sealed class SpineWorldViewer(CanvasRenderer renderer, string spineRoot) : IGpuWorldView, IDisposable
{
    private const uint Width = 1600, Height = 860;
    private const string Entry = "use engine.world_view;\nuse ui2d_draw.frag;\nuse engine.text.frag;\n";

    private static readonly InboxId<uint> NameChars = new("viewNameChars");
    private static readonly InboxId<NameSpan> NameSpans = new("viewNameSpans");

    private SpineHost? _host;
    private Texture? _target;
    private Handle _texture;
    private long _frame;
    private Vector2 _pointer;
    private uint _presses;
    private int _scroll;
    private IReadOnlyList<string>? _names;
    private uint[] _chars = [];
    private NameSpan[] _spans = [];

    /// <summary>Why the viewer plan did not compile, or null.</summary>
    public string? Problem { get; private set; }

    public Handle Texture
    {
        get
        {
            if (_target is null)
            {
                _target = renderer.CreateTarget("spine world viewer", Width, Height);
                _texture = renderer.Shown(_target);
            }
            return _texture;
        }
    }

    public Vector2 Size => new(Width, Height);

    public bool Showing { get; set; }

    public void Point(Vector2 at, bool pressed)
    {
        _pointer = at;
        if (pressed)
            _presses++;
    }

    public void Scroll(int rows) => _scroll = Math.Max(0, _scroll + rows);

    /// <summary>Draws the table from <paramref name="world"/>, which has run this frame already.</summary>
    internal void Render(CommandBuffer commands, SpineHost world, float time, float dt)
    {
        if (!Showing || Problem is not null)
            return;
        _ = Texture;
        if (_host is null)
        {
            _host = renderer.CreateSpineHost();
            try
            {
                _host.LoadSources([("world_view.xs", Entry)], spineRoot);
            }
            catch (Exception e)
            {
                Problem = e.Message;
                Console.Error.WriteLine($"spine: no world viewer: {e.Message}");
                return;
            }
        }

        IGpuBridge bridge = _host.Bridge;
        SpineWorldView? view = world.World;
        if (view is not null)
        {
            bridge.SetScalar("viewMeta", view.Meta);
            bridge.SetScalar("viewPresence", view.Presence);
            bridge.SetScalar("viewEntities", (uint)view.Entities);
            bridge.SetScalar("viewWords", (uint)view.PresenceWords);
            bridge.SetScalar("viewComponents", (uint)view.Components);
            bridge.SetScalar("viewKinds", (uint)view.Kinds.Count);
            bridge.SetScalar("viewCpuEnd", view.CpuEnd);
            SendNames(bridge, view.Kinds);
        }
        else
            bridge.SetScalar("viewPresence", 0ul);

        bridge.SetScalar("viewPresses", _presses);
        bridge.SetScalar("viewScroll", (uint)_scroll);
        bridge.SetScalar("viewSize", new Vector2(Width, Height));
        bridge.SetScalar("viewBack", Of(DebugPalette.Panel));
        bridge.SetScalar("viewHead", Of(DebugPalette.Control));
        bridge.SetScalar("viewRow", Of(DebugPalette.ContainerFill));
        bridge.SetScalar("viewHover", Of(DebugPalette.HoveredFill));
        bridge.SetScalar("viewPicked", Of(DebugPalette.SelectedFill));
        bridge.SetScalar("viewText", Of(DebugPalette.Text));
        bridge.SetScalar("viewDim", Of(DebugPalette.TextDim));
        bridge.SetScalar("viewWarn", Of(DebugPalette.Warning));

        // ui2d hit-tests the table's rows against tree 0's pointer.
        Span<SpineUiTreeMount> mounts = bridge.WriteInbox(SpineCanvasBridge.UiTrees, 1);
        mounts[0] = new SpineUiTreeMount
        {
            Basis = new Vector4(1f, 0f, 0f, 1f),
            Origin = new Vector4(0f, 0f, _pointer.X, _pointer.Y),
            Tint = Vector4.One,
            Clip = new Vector4(0f, 0f, Width, Height),
            DrawnThisFrame = 1u,
        };

        _host.RunFrame(commands, _target!, _frame, Math.Max(0, _frame - 1), time, dt, 0f);
        _frame++;
    }

    /// <summary>Every kind's name, packed four characters a uint, and where each starts; rebuilt when the world's plan changes.</summary>
    private void SendNames(IGpuBridge bridge, IReadOnlyList<string> kinds)
    {
        if (!ReferenceEquals(kinds, _names))
        {
            _names = kinds;
            var bytes = new List<byte>();
            _spans = new NameSpan[kinds.Count];
            for (int k = 0; k < kinds.Count; k++)
            {
                _spans[k] = new NameSpan { Start = (uint)bytes.Count, Length = (uint)kinds[k].Length };
                foreach (char c in kinds[k])
                    bytes.Add(c is >= ' ' and <= '~' ? (byte)c : (byte)'?');
            }
            while (bytes.Count % 4 != 0)
                bytes.Add(0);
            _chars = MemoryMarshal.Cast<byte, uint>(bytes.ToArray()).ToArray();
        }

        _chars.CopyTo(bridge.WriteInbox(NameChars, _chars.Length));
        _spans.CopyTo(bridge.WriteInbox(NameSpans, _spans.Length));
    }

    /// <summary>A palette colour as plain RGBA: the palette holds theme roles, which only the canvas resolves itself.</summary>
    private static Vector4 Of(Xanadu.Core.Maths.Color paint)
    {
        Xanadu.Core.Maths.Color c = UiPaint.Resolve(paint, UiThemes.All[UiThemes.IndexOf(UiThemes.Debug)]);
        return new(c.R, c.G, c.B, c.A);
    }

    public void Dispose()
    {
        _host?.Dispose();
        _target?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NameSpan
    {
        public uint Start;
        public uint Length;
    }
}
