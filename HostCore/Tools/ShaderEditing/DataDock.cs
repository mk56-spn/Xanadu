using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the DATA panel of the IDE's world (<c>ide.data</c>) shows, sent over <see cref="IdeDataLink"/>: a tab a watched
/// resource of the open stack and, of the one in front, the rows around those in sight (<see cref="DataRows"/>), read
/// from a canvas stack's reports or a running Spine world's readback (<see cref="SpineDataRead"/>), or its image, drawn
/// in the panel's slot (<see cref="DataImageView"/>). Carries out what the panel asks (<see cref="Request"/>). With a canvas
/// stack's frame stopped after a node, "changed" is against the watch's copy made just before that node, and BEFORE
/// shows that copy. Also the code's inline values of what is watched.
/// </summary>
internal sealed class DataDock(CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode slot, IdeDataLink link) : IDisposable
{
    private readonly DataImageView _image = new(renderer, canvasParent, zIndex, slot);

    private Entity[] _tabs = [];
    private string? _active;
    private int _turn;

    /// <summary>The rows last read of what is shown and those read before them, for the rows that changed.</summary>
    private (string? Name, byte[] Bytes, long First) _now = (null, [], 0), _was = (null, [], 0);

    /// <summary>Brings <paramref name="name"/>'s tab forward in DATA.</summary>
    public void Focus(string name) => _active = name;

    /// <summary>Carries out an ask of the panel's: a tab picked or closed, the pool's next image; false for any other.</summary>
    public bool Request(IdeRequest request, StackPlan plan)
    {
        if (request.Verb == IdeRequest.DataTurn)
        {
            _turn += (int)request.Value;
            return true;
        }
        if (request.Verb is not (IdeRequest.DataPick or IdeRequest.DataClose))
            return false;
        int at = (int)request.Value - 1;
        if (at < 0 || at >= _tabs.Length || _tabs[at] is not { IsNull: false } tab || tab.Parent != plan.Root)
            return true;
        if (request.Verb == IdeRequest.DataClose)
            plan.Watch(tab, false);
        else
            _active = tab.GetComponent<Name>().Value;
        return true;
    }

    /// <summary>Once a frame: the panel's tabs, rows or image, and the code's inline values, for <paramref name="session"/>.</summary>
    public void Update(Entity session)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        SpinePreview? spine = view is EffectPreview { Spine.Active: true } fx ? fx.Spine : null;
        CompiledShader? compiled = session.GetComponent<LastBuild>().Stack;

        _tabs = [.. plan.WatchedResources.Take(IdeDataLink.MostTabs)];
        Entity current = _tabs.FirstOrDefault(e => e.GetComponent<Name>().Value == _active);
        if (current.IsNull && _tabs.Length > 0)
            current = _tabs[0];
        _active = current.IsNull ? _active : current.GetComponent<Name>().Value;
        bool image = !current.IsNull && current.Tags.Has<ImageResource>();
        link.Tabs = [.. _tabs.Select(tab => new IdeDataTab
        {
            Name = IdeGameRow.Words.Of(tab.GetComponent<Name>().Value),
            Flags = (tab == current ? IdeDataTab.Chosen : 0) | (tab.Tags.Has<ImageResource>() ? IdeDataTab.Image : 0),
        })];
        (link.Flags, link.Images) = (image ? IdeDataLink.Image : current.IsNull ? IdeDataLink.None : 0, spine?.Data.Pool?.Count ?? 1);

        // What isn't shown isn't read back.
        bool shows = link.Query.Shows && !current.IsNull;
        spine?.Data.Watch(shows ? _active : null, spine.Plan);
        _image.Show(shows && image);
        if (_turn != 0 && shows && image)
            spine?.Data.Turn(_turn);
        _turn = 0;
        if (current.IsNull)
        {
            link.Line = "Nothing watched: WATCH a list, pool, event, relation, component or image in RESOURCES or INSPECT.";
            link.Show(null, IdeDataPage.Empty);
        }
        else if (shows && image)
        {
            link.Line = spine is not null ? _image.UpdateSpine(_active!, spine.Data, link.Query) : _image.Update(_active!, link.Query);
            link.Show(_active, IdeDataPage.Empty);
        }
        else if (shows && spine is not null)
            ShowWorld(_active!, spine.Data);
        else if (shows)
            ShowStack(_active!, view.Material, compiled);
        session.EmitSignal(new WatchedValues(Inline(plan, spine, view.Material, compiled)));
    }

    /// <summary>A running Spine world's list, pool, event, relation, component or tag: the rows it read back around those in sight.</summary>
    private void ShowWorld(string name, SpineDataRead data)
    {
        IdeDataQuery query = link.Query;
        if (data.Slot is not { } slot)
        {
            Waiting(name, $"{name}: not in the running world");
            return;
        }
        data.Look(query.Top, query.Fits);
        string what = slot.Kind is not null ? "entities" : slot.KeysAt > 0 ? "events" : "rows";
        int size = slot.Kind is null ? slot.Layout.Stride : slot.Stride;
        string each = size > 0 ? $" · {size:N0} B each" : "";
        if (data.Name != name || data.Bytes is not { } bytes || data.Rows is not { } total)
        {
            Waiting(name, $"{slot.Type}{(data.Rows is { } all ? $" · {all:N0} {what}" : "")}{each} · waiting for the world…");
            return;
        }
        Record(name, bytes, data.First);
        string when = (data.Frame is { } frame ? $"frame {frame:N0} (held)" : "live")
            + (slot.Dropped ? " · nothing consumes it, so its emits keep nothing" : slot.KeysAt > 0 ? $" · {slot.Capacity:N0} a frame" : "");
        link.Line = $"{slot.Type} · {Span(what, total)}{each} · {when}";
        link.Show(name, DataRows.Page(slot.Layout, bytes, data.First, total, query.Top, query.Plot, slot.ByEntity, Was(name), _was.First));
    }

    /// <summary>A canvas stack's watched buffer: the window its watch copies out, moved to the rows in sight.</summary>
    private void ShowStack(string name, CanvasMaterial? material, CompiledShader? compiled)
    {
        BuildBuffer? made = compiled?.Build?.Shape.Buffers?.FirstOrDefault(b => b.Name == name);
        bool stored = made?.Stored == true;
        long total = stored ? 1 : made is { HostSized: true } ? material?.Lists.LengthOf(name) ?? 0 : made?.Count ?? 0;
        long first = Math.Clamp(link.Query.Top, 0, Math.Max(0, total - 1));
        if (material is not null && !stored)
            material.Set(WatchNodes.BufPrefix + name, new Vector4(first, Math.Min(WatchNodes.WindowRows, total - first), 0, 0));
        if (compiled is null || !compiled.BufferLayouts.TryGetValue(name, out BufferLayout? layout))
        {
            Waiting(name, $"{name}: waiting for compile…");
            return;
        }
        if (material is null || !material.Reports.TryGetBytes(WatchNodes.OutPrefix + name, out byte[] bytes) || bytes.Length < layout.Stride)
        {
            Waiting(name, stored ? "stored · waiting for GPU…" : $"{total:N0} rows · waiting…");
            return;
        }
        // Stopped after a node: compared with the copy made just before it, not with last frame.
        byte[]? before = material.Cut is not null && material.Reports.TryGetBytes(WatchNodes.BeforePrefix + name, out byte[] b)
            && b.Length == bytes.Length ? b : null;
        Record(name, bytes, first);
        string side = before is null ? "" : link.Query.Before ? " · before the node" : " · after the node";
        link.Flags |= before is null ? 0 : IdeDataLink.HasBefore;
        link.Line = (stored ? $"stored · {layout.Stride} B" : $"{Span("rows", total)} · {layout.Stride} B each") + side;
        bool old = before is not null && link.Query.Before;
        ReadOnlySpan<byte> against = old ? bytes : before ?? Was(name);
        link.Show(name, DataRows.Page(layout, old ? before : bytes, first, total, link.Query.Top, link.Query.Plot, entities: false,
            against, before is null ? _was.First : first));
    }

    /// <summary>New rows of <paramref name="name"/> came: those before them are what changed rows are told against.</summary>
    private void Record(string name, byte[] bytes, long first)
    {
        if (ReferenceEquals(bytes, _now.Bytes) && name == _now.Name)
            return;
        (_was, _now) = (_now, (name, bytes, first));
    }

    private ReadOnlySpan<byte> Was(string name) => _was.Name == name ? _was.Bytes : [];

    private void Waiting(string name, string line)
    {
        link.Line = line;
        link.Show(name, IdeDataPage.Empty);
    }

    /// <summary>Which rows are in sight, of how many.</summary>
    private string Span(string what, long total)
    {
        long last = Math.Min(link.Query.Top + link.Query.Fits, total) - 1;
        return last < link.Query.Top ? $"{total:N0} {what}" : $"{what} {link.Query.Top:N0}..{last:N0} of {total:N0}";
    }

    /// <summary>The code's inline values: each watched buffer's first row (of a Spine world, only what DATA reads).</summary>
    private static Dictionary<string, string> Inline(StackPlan plan, SpinePreview? spine, CanvasMaterial? material, CompiledShader? compiled)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (spine is not null)
        {
            if (spine.Data is { Name: { } name, First: 0, Bytes: { } bytes, Slot: { } slot } && DataRows.Summarize(bytes, slot.Layout) is { } first)
                values[name] = first;
            return values;
        }
        foreach (string name in plan.WatchedBuffers)
            if (material is not null && compiled is not null && compiled.BufferLayouts.TryGetValue(name, out BufferLayout? layout)
                && material.Reports.TryGet(WatchNodes.OutPrefix + name, out ReadOnlySpan<byte> bytes) && DataRows.Summarize(bytes, layout) is { } line)
                values[name] = line;
        return values;
    }

    public void Dispose() => _image.Dispose();
}
