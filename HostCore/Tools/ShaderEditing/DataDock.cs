using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands on the DATA footer dock's tab bar.</summary>
internal enum DataDockCommand { PickTab, CloseTab }

/// <summary>
/// The footer DATA dock: tabs for every watched resource of the open stack, switching between
/// <see cref="DataTableView"/> (with optional <see cref="DataPlotView"/>) for buffers and
/// <see cref="DataImageView"/> for images.
/// </summary>
internal sealed class DataDock : IDisposable
{
    private readonly UiNode _root, _tabs, _empty, _body;
    private readonly DataTableView _table;
    private readonly DataImageView _image;
    private readonly IDisposable _presses;

    private string? _active;
    private int _tabsVersion = -1;
    private (DataDockCommand Command, Entity Target)? _pending;

    public DataDock(EntityStore entities, CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode footerSlot)
    {
        _root = footerSlot.Column().Grow().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode header = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Stretch();
        _tabs = header.Row().Grow().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center);
        _root.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        _body = _root.Column().Grow().Cross(StackCrossAlignment.Stretch);
        _empty = _body.Text("No resources watched. Click ○ beside a buffer or image in RESOURCES (or WATCH in INSPECTOR).", UiType.Small).DimText();

        _table = new DataTableView(entities, _body);
        _image = new DataImageView(entities, renderer, canvasParent, zIndex, _body);
        _table.Show(false);

        _presses = UiCommandEvents.OnPressed<DataDockCommand>(entities, (cmd, _, btn) =>
        {
            if (btn.TryGetComponent(out Subject subject))
                _pending = (cmd, subject.Target);
        });
    }

    /// <summary>Selects <paramref name="name"/> as the active tab in DATA.</summary>
    public void Focus(string name)
    {
        _active = name;
        _tabsVersion = -1;
    }

    /// <summary>
    /// Updates the dock's tabs, live views and the code's inline values for <paramref name="session"/>: a canvas stack's
    /// watched buffers and images from its reports, a running Spine world's lists, pools, components, tags and images from its readback
    /// (<see cref="SpineDataRead"/>).
    /// </summary>
    public void Update(Entity session, bool open)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        SpinePreview? spine = view is EffectPreview { Spine.Active: true } fx ? fx.Spine : null;
        CanvasMaterial? material = view.Material;
        CompiledShader? compiled = session.GetComponent<LastBuild>().Stack;
        if (spine is not null)
            SpineInlays(session, spine.Data);
        else
            UpdateInlays(session, plan, material, compiled);
        string? wants = open ? Show(plan, spine, material, compiled) : null;
        if (!open)
            _image.Show(false);
        spine?.Data.Want(wants, spine.Plan);
    }

    /// <summary>The open dock's tabs and the tab in front; what it reads from a Spine world, if any.</summary>
    private string? Show(StackPlan plan, SpinePreview? spine, CanvasMaterial? material, CompiledShader? compiled)
    {
        if (_pending is { } pending)
        {
            _pending = null;
            if (!pending.Target.IsNull && pending.Target.Parent == plan.Root)
            {
                if (pending.Command == DataDockCommand.CloseTab)
                    plan.Watch(pending.Target, false);
                else
                    _active = pending.Target.GetComponent<Name>().Value;
                _tabsVersion = -1;
            }
        }

        List<Entity> watched = [.. plan.WatchedResources];
        if (watched.Count == 0)
        {
            if (_tabsVersion != 0)
            {
                _tabsVersion = 0;
                UiLayout.DeleteChildren(_tabs.Entity);
            }
            _empty.Hidden(false);
            _table.Show(false);
            _image.Show(false);
            return null;
        }

        Entity current = watched.FirstOrDefault(e => e.GetComponent<Name>().Value == _active);
        if (current.IsNull)
        {
            current = watched[0];
            _active = current.GetComponent<Name>().Value;
            _tabsVersion = -1;
        }

        if (_tabsVersion != plan.Version)
        {
            _tabsVersion = plan.Version;
            RebuildTabs(watched, _active!);
        }

        _empty.Hidden(true);
        bool isImage = current.Tags.Has<ImageResource>();
        _table.Show(!isImage);
        _image.Show(isImage);
        if (spine is not null)
        {
            spine.Data.Want(_active, spine.Plan);
            if (isImage)
                _image.UpdateSpine(_active!, spine.Data);
            else
                _table.UpdateSpine(_active!, spine.Data);
            return _active;
        }
        if (isImage)
            _image.Update(_active!);
        else
            _table.Update(_active!, material, compiled);
        return null;
    }

    /// <summary>The code's inline value of what DATA reads from the world: its first row.</summary>
    private static void SpineInlays(Entity session, SpineDataRead data)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (data is { Name: { } name, First: 0, Bytes: { } bytes, Slot: { } slot } && DataCells.Summarize(bytes, slot.Layout) is { } summary)
            values[name] = summary;
        session.EmitSignal(new WatchedValues(values));
    }

    private static void UpdateInlays(Entity session, StackPlan plan, CanvasMaterial? material, CompiledShader? compiled)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in plan.WatchedBuffers)
            if (DataTableView.Summarize(name, material, compiled) is { } summary)
                values[name] = summary;
        session.EmitSignal(new WatchedValues(values));
    }

    private void RebuildTabs(List<Entity> watched, string active)
    {
        UiLayout.DeleteChildren(_tabs.Entity);
        foreach (Entity entity in watched)
        {
            string name = entity.GetComponent<Name>().Value;
            bool chosen = name == active;
            UiNode group = _tabs.Row().Height(PlanRows.RowHeight).Cross(StackCrossAlignment.Center);
            group.Button(name, UiType.Small).Height(PlanRows.RowHeight).QuietChosen(chosen)
                .With(UiCommand.Of(DataDockCommand.PickTab)).With(new Subject(entity));
            group.Button("×", UiType.Small).Size(PlanRows.RowHeight, PlanRows.RowHeight).Quiet()
                .Tooltip("Stop watching").With(UiCommand.Of(DataDockCommand.CloseTab)).With(new Subject(entity));
        }
    }

    public void Dispose()
    {
        _presses.Dispose();
        _table.Dispose();
        _image.Dispose();
    }
}
