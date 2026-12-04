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
    private readonly DataPlotView _plot;
    private readonly DataImageView _image;
    private readonly IDisposable _presses;

    private string? _active;
    private int _tabsVersion = -1;
    private (DataDockCommand Command, Entity Target)? _pending;

    public DataDock(EntityStore entities, CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode footerSlot)
    {
        _root = footerSlot.Column().Grow().Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode header = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Stretch();
        header.Text("DATA", UiType.Small).DimText();
        _tabs = header.Row().Grow().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center);
        _body = _root.Column().Grow().Cross(StackCrossAlignment.Stretch);
        _empty = _body.Text("No resources watched. Click ○ beside a buffer or image in RESOURCES (or WATCH in INSPECTOR).", UiType.Small).DimText();

        _table = new DataTableView(entities, _body);
        _plot = new DataPlotView(renderer, canvasParent, zIndex);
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

    /// <summary>Updates the dock's tabs, live views and the code's inline values for <paramref name="session"/>.</summary>
    public void Update(Entity session, bool open)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        CanvasMaterial? material = session.GetComponent<ShaderPreview>().View.Material;
        CompiledShader? compiled = session.GetComponent<LastBuild>().Stack;
        UpdateInlays(session, plan, material, compiled);
        if (!open)
        {
            _plot.Show(false);
            _image.Show(false);
            return;
        }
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
            _plot.Show(false);
            _image.Show(false);
            return;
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
        if (isImage)
        {
            _plot.Show(false);
            _image.Update(_active!);
        }
        else
        {
            Rect2 bodyBox = UiLayout.Box(_body.Entity);
            Rect2 plotArea = new(bodyBox.Position.X, bodyBox.Position.Y + PlanRows.RowHeight + UiMetrics.Space.Xs,
                bodyBox.Size.X, Math.Max(0, bodyBox.Size.Y - PlanRows.RowHeight - UiMetrics.Space.Xs));
            _table.Update(_active!, material, compiled, _plot, plotArea);
        }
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
            group.Button(name, UiType.Small).Height(PlanRows.RowHeight).Quiet().Chosen(chosen)
                .With(UiCommand.Of(DataDockCommand.PickTab)).With(new Subject(entity));
            group.Button("×", UiType.Small).Size(PlanRows.RowHeight, PlanRows.RowHeight).Quiet()
                .Tooltip("Stop watching").With(UiCommand.Of(DataDockCommand.CloseTab)).With(new Subject(entity));
        }
    }

    public void Dispose()
    {
        _presses.Dispose();
        _table.Dispose();
        _plot.Dispose();
        _image.Dispose();
    }
}
