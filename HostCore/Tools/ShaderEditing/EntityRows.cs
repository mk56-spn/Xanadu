using System;
using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The ENTITY section of RESOURCES while INSPECT has picked a Spine entity (<see cref="SpineInspection"/>): its id and
/// revision, the others drawn at the pixel (a press on one inspects it), its tags, then each component with its
/// fields' values, live. The rows are made again only when what it holds changes shape (another entity, a component or
/// tag added or gone); the values are set in place.
/// </summary>
internal enum EntityCommand { Inspect }

internal sealed class EntityRows : IDisposable
{
    /// <summary>Seconds between readings, as the gauges.</summary>
    private const float Refresh = 0.25f;

    /// <summary>Other entities at the pixel offered, as many as fit the panel's width.</summary>
    private const int MostOthers = 4;

    private readonly UiNode _column;
    private readonly UiNode _id;
    private readonly UiNode _under;
    private readonly UiNode _rows;
    private readonly List<UiNode> _values = [];
    private readonly IDisposable _presses;
    private List<uint> _others = [];
    private SpineInspection? _shown;
    private string _shape = "";
    private float _next;

    public EntityRows(UiNode parent)
    {
        _column = parent.Column().Gap(UiMetrics.Space.Xxs).Cross(StackCrossAlignment.Stretch).Hidden();
        UiNode head = _column.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
        head.Text("ENTITY", UiType.Small).DimText();
        _id = head.Text("", UiType.Small).Grow().Align(TextAlign.Right);
        _under = _column.Row().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center);
        _rows = _column.Column().Gap(UiMetrics.Space.Xxs).Cross(StackCrossAlignment.Stretch);
        // A press on another entity drawn at the pixel inspects it: its place in the list shown is on the button.
        _presses = UiCommandEvents.OnPressed<EntityCommand>(parent.Entity.Store, (_, _, button) =>
        {
            if (ListIndex.Of(button) is var at and >= 0 && at < _others.Count)
                _shown?.Choose(_others[at]);
        });
    }

    public void Dispose() => _presses.Dispose();

    /// <summary>Shows what <paramref name="inspection"/> holds (none, or nothing picked: hidden), at most every <see cref="Refresh"/> seconds.</summary>
    public void Show(SpineInspection? inspection)
    {
        float time = Environment.TickCount64 / 1000f;
        if (time < _next)
            return;
        _next = time + Refresh;
        bool shown = inspection is { Entity: > 0 };
        _column.Hidden(!shown);
        if (!shown)
            return;

        _shown = inspection;
        uint id = inspection!.Entity - 1;
        SpinePicked? picked = inspection.Picked;
        _id.SetText(picked is null ? $"{id} · gone" : $"{id} · rev {picked.Revision}");
        List<uint> others = [.. inspection.Under.Where(u => u != id).Take(MostOthers)];
        if (!others.SequenceEqual(_others))
        {
            _others = others;
            UiLayout.DeleteChildren(_under.Entity);
            _under.Text(others.Count > 0 ? "also here" : "nothing else here", UiType.Caption).DimText();
            for (int i = 0; i < others.Count; i++)
                _under.Button($"{others[i]}", UiType.Caption).Secondary().With(UiCommand.Of(EntityCommand.Inspect)).With(new ListIndex(i))
                    .Tooltip("Inspect this entity instead: it is drawn here too");
        }
        string shape = picked is null ? $"{id}" : $"{id}|{string.Join(",", picked.Tags)}|{string.Join(",", picked.Components.Select(c => c.Name + ":" + string.Join(",", c.Fields.Select(f => f.Field))))}";
        if (shape != _shape)
        {
            _shape = shape;
            Build(picked);
        }
        if (picked is not null)
        {
            int v = 0;
            foreach ((string _, IReadOnlyList<(string Field, string Value)> fields) in picked.Components)
                foreach ((string _, string value) in fields)
                    if (v < _values.Count)
                        _values[v++].SetText(value);
        }
    }

    private void Build(SpinePicked? picked)
    {
        UiLayout.DeleteChildren(_rows.Entity);
        _values.Clear();
        if (picked is null)
            return;
        if (picked.Tags.Count > 0)
            _rows.Text("tags: " + string.Join(" ", picked.Tags), UiType.Caption);
        foreach ((string name, IReadOnlyList<(string Field, string Value)> fields) in picked.Components)
        {
            _rows.Text(name, UiType.Small).AccentText();
            foreach ((string field, string _) in fields)
            {
                UiNode row = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                row.Text(field, UiType.Caption).DimText();
                _values.Add(row.Text("", UiType.Caption).Grow().Align(TextAlign.Right));
            }
        }
    }
}
