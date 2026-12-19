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
/// fields' values, its place in the entity tree (its parent and children, each a press inspects it), and its relations
/// (each type's rows, key and fields), live. A field of up to four numbers is a value field: scrubbed, typed or reset,
/// it writes the component's field into the world by name (<see cref="SpinePreview.Write"/>); one being edited stops
/// following the world until a moment after. The rows are made again only when what it holds changes shape (another
/// entity, a component, tag, relation row or tree member added or gone); the values are set in place.
/// </summary>
internal enum EntityCommand { Inspect }

internal sealed class EntityRows : IDisposable
{
    /// <summary>Seconds between readings, as the gauges.</summary>
    private const float Refresh = 0.25f;

    /// <summary>Other entities at the pixel offered, as many as fit the panel's width.</summary>
    private const int MostOthers = 4;

    /// <summary>Seconds a field edited by hand stays as the hand left it before following the world again.</summary>
    private const float Settle = 1.5f;

    /// <summary>The widest a value field gets before the panel is laid out.</summary>
    private const float FieldWidth = 260;

    /// <summary>A field's row: its value field (or, past four numbers, its text) and when it was last edited.</summary>
    private sealed class Shown(UiNode node, bool editable)
    {
        public UiNode Node { get; } = node;
        public bool Editable { get; } = editable;
        public float Edited { get; set; } = float.MinValue;
    }

    private readonly UiNode _column;
    private readonly UiNode _id;
    private readonly UiNode _under;
    private readonly UiNode _rows;
    private readonly List<Shown> _values = [];
    private readonly IDisposable _presses;
    private List<uint> _others = [];
    private SpinePreview? _spine;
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
        _column.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        // A press on an entity button (another at the pixel, a parent, a child, a link's target) inspects its entity id.
        _presses = UiCommandEvents.OnPressed<EntityCommand>(parent.Entity.Store, (_, command, _) =>
        {
            if (command.Arg >= 0)
                _shown?.Choose((uint)command.Arg);
        });
    }

    public void Dispose() => _presses.Dispose();

    /// <summary>Shows what <paramref name="spine"/>'s inspection holds (none, or nothing picked: hidden), at most every <see cref="Refresh"/> seconds.</summary>
    public void Show(SpinePreview? spine)
    {
        _spine = spine;
        SpineInspection? inspection = spine?.Inspection;
        float time = Environment.TickCount64 / 1000f;
        if (time < _next)
            return;
        _next = time + Refresh;
        bool showing = inspection is { Entity: > 0 };
        _column.Hidden(!showing);
        if (!showing)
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
                InspectButton(_under, others[i], "Inspect this entity instead: it is drawn here too");
        }
        string shape = picked is null ? $"{id}" : Shape(id, picked);
        if (shape != _shape)
        {
            _shape = shape;
            Build(picked);
        }
        if (picked is not null)
        {
            int v = 0;
            foreach (SpinePickedField field in AllFields(picked))
            {
                if (v >= _values.Count)
                    break;
                Shown shown = _values[v++];
                if (!shown.Editable)
                    shown.Node.SetText(field.Text);
                else if (time - shown.Edited > Settle && !Editing(shown.Node.Entity))
                    UiValueFields.Set(shown.Node.Entity, field.Numbers);
            }
        }
    }

    /// <summary>The fields shown, in the order the rows were made: each component's, then each relation row's.</summary>
    private static IEnumerable<SpinePickedField> AllFields(SpinePicked picked) =>
        picked.Components.SelectMany(c => c.Fields).Concat(picked.Relations.SelectMany(r => r.Fields));

    /// <summary>What a rebuilt set of rows depends on: names, rows, links and tree members, not the values they hold.</summary>
    private static string Shape(uint id, SpinePicked picked)
    {
        string components = string.Join(",", picked.Components.Select(c => c.Name + ":" + string.Join(",", c.Fields.Select(f => f.Name))));
        string relations = string.Join(";", picked.Relations.Select(r => $"{r.Name}:{r.KeyType}:{r.Key}:{string.Join(",", r.Fields.Select(f => f.Name))}"));
        return $"{id}|{string.Join(",", picked.Tags)}|{components}|{picked.Parent}|{picked.ChildTotal}:{string.Join(",", picked.Children)}|{relations}";
    }

    /// <summary>A button that inspects entity <paramref name="target"/>.</summary>
    private static UiNode InspectButton(UiNode parent, uint target, string tip = "Inspect this entity") =>
        parent.Button($"{target}", UiType.Caption).Secondary().With(UiCommand.Of(EntityCommand.Inspect, (int)target)).Tooltip(tip);

    /// <summary>Whether a slot of the value field is taking typing.</summary>
    private static bool Editing(Entity field) =>
        field.GetComponent<UiValueField>().Slots.Any(slot => !slot.IsNull && slot.Tags.Has<TextFieldFocused>());

    private void Build(SpinePicked? picked)
    {
        UiLayout.DeleteChildren(_rows.Entity);
        _values.Clear();
        if (picked is null)
            return;
        if (picked.Tags.Count > 0)
            _rows.Text("tags: " + string.Join(" ", picked.Tags), UiType.Caption);
        float width = UiLayout.Box(_rows.Entity).Size.X is > 0 and var laid ? laid : FieldWidth;
        foreach ((string name, IReadOnlyList<SpinePickedField> fields) in picked.Components)
        {
            _rows.Text(name, UiType.Small).AccentText();
            foreach (SpinePickedField field in fields)
            {
                if (field.Numbers.Length is 0 or > 4)
                {
                    UiNode row = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                    row.Text(field.Name, UiType.Caption).DimText();
                    _values.Add(new Shown(row.Text("", UiType.Caption).Grow().Align(TextAlign.Right), editable: false));
                    continue;
                }
                UiValueShape shape = UiValueShape.Vector(field.Numbers.Length, field.Whole ? field.Signed ? UiScalar.Int : UiScalar.UInt : UiScalar.Float);
                var shown = new Shown(_rows.ValueField(field.Name, shape, field.Numbers, width), editable: true);
                (uint entity, string component, string named) = (_shown!.Entity - 1, name, field.Name);
                shown.Node.Entity.OnValueChanged((values, _) =>
                {
                    shown.Edited = Environment.TickCount64 / 1000f;
                    _spine?.Write(entity, component, named, UiValueFields.AsVector(values));
                });
                _values.Add(shown);
            }
        }
        if (picked.Parent is not null || picked.ChildTotal > 0)
        {
            _rows.Text("tree", UiType.Small).DimText();
            if (picked.Parent is { } parent)
            {
                UiNode row = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                row.Text("parent", UiType.Caption).DimText();
                InspectButton(row, parent);
            }
            if (picked.ChildTotal > 0)
            {
                int shown = picked.Children.Count;
                string label = shown < picked.ChildTotal ? $"children ({shown} of {picked.ChildTotal})" : $"children ({picked.ChildTotal})";
                _rows.Text(label, UiType.Caption).DimText();
                UiNode grid = _rows.Grid(4, UiMetrics.Space.Xxs);
                foreach (uint child in picked.Children)
                    InspectButton(grid, child);
            }
        }
        if (picked.Relations.Count > 0)
        {
            _rows.Text("relations", UiType.Small).DimText();
            foreach (SpinePickedRelation relation in picked.Relations)
            {
                _rows.Text(relation.Name, UiType.Small).AccentText();
                UiNode keyRow = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                keyRow.Text("key", UiType.Caption).DimText();
                if (relation.Link)
                    InspectButton(keyRow, relation.Key);
                else
                    keyRow.Text(relation.KeyType == "int" ? ((int)relation.Key).ToString() : relation.Key.ToString(), UiType.Caption)
                        .Grow().Align(TextAlign.Right);
                foreach (SpinePickedField field in relation.Fields)
                {
                    UiNode row = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                    row.Text(field.Name, UiType.Caption).DimText();
                    _values.Add(new Shown(row.Text(field.Text, UiType.Caption).Grow().Align(TextAlign.Right), editable: false));
                }
            }
        }
    }
}
