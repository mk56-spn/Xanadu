using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The values column: every value the shader declares, except the ones the lab
/// fills itself, as the shared setting fields the XIF editor shows too (a value
/// field of the value's shape, a pick for <c>[Options]</c>, the colour picker for a
/// <c>[Colour]</c> or <c>uniform colour</c>), then a field for
/// each play stand-in the code reads. Values are kept by name across
/// recompiles and put on the preview's materials each frame
/// (<see cref="Apply"/>). The fields are ECS UI on a layer of their own over
/// the editor's chrome; the column is rebuilt only when what it shows changes.
/// </summary>
internal sealed class EditorTuning : IDisposable
{
    private readonly UiNode _column;
    private readonly float _pad;
    private readonly HashSet<string> _filledByLab;

    /// <summary>The shader's own values in declaration order.</summary>
    private readonly List<MaterialParam> _declared = [];

    /// <summary>The play values the code reads that the editor stands in for (<see cref="PlayStandIns"/>), under the shader's own.</summary>
    private readonly List<PlayStandIns.Slider> _standIns = [];

    /// <summary>Every value as last tuned, by name: kept when a compile drops a value, for when it comes back.</summary>
    private readonly Dictionary<string, float[]> _tuned = [];

    /// <summary>Values no field shows, put on the materials with the rest: a drag's (<see cref="DragPreview"/>).</summary>
    private Dictionary<string, float[]> _held = [];

    /// <summary>Each value's field (or a pick's button) as built.</summary>
    private readonly Dictionary<string, Entity> _fields = [];

    /// <summary>The colour fields, by value name: polled each frame, as colour fields are.</summary>
    private readonly Dictionary<string, Entity> _colours = [];

    private Rect2 _area;
    private string _shown = "";

    /// <param name="scroll">Where the fields go: a scroll view in the side column's flow, which they fill.</param>
    /// <param name="pad">Room around the fields, inside the scroll view (a padded box around it would be one more level for
    /// the GPU layout to wait on).</param>
    public EditorTuning(UiNode scroll, float pad, IEnumerable<string> filledByLab)
    {
        _filledByLab = [.. filledByLab];
        _pad = pad;
        _column = scroll.Add(new Column(gap: UiMetrics.Space.Sm, pad: pad, cross: StackCrossAlignment.Start)).Node;
    }

    /// <summary>Where the fields are, as laid out.</summary>
    public Rect2 Area => _area;

    /// <summary>Takes the column's laid-out box; the fields are made again when it changes width.</summary>
    public void Follow()
    {
        Rect2 box = UiLayout.Box(_column.Entity).Grow(-_pad);
        bool wider = !Mathf.IsEqualApprox(box.Size.X, _area.Size.X);
        _area = box;
        if (wider)
            Rebuild();
        foreach ((string name, Entity field) in _colours)
            FollowColour(name, field);
    }

    /// <summary>A colour field: the picker dragged or a colour typed tunes its value; otherwise it shows the value.</summary>
    private void FollowColour(string name, Entity field)
    {
        int channels = _tuned[name].Length;
        if (UiColorField.TakeLive(field, out Color live))
            Tune(name, UiValueFields.FromColour(live, channels));
        if (UiColorField.TakeCommit(field, out Color picked))
            Tune(name, UiValueFields.FromColour(picked, channels));
        else if (!UiColorField.IsEditing(field))
            UiColorField.Show(field, UiValueFields.AsColour(_tuned[name]));
    }

    /// <summary>Takes a fresh compile's values: new ones start at their defaults, kept ones keep their tuning.</summary>
    public void Use(ShaderParam[] declared)
    {
        _declared.Clear();
        foreach (ShaderParam param in declared)
        {
            if (_filledByLab.Contains(param.Name) || StackGraph.Generated(param.Name))
                continue;
            MaterialParam described = MaterialParams.Describe(param);
            _declared.Add(described);
            Remember(described);
        }

        Rebuild();
    }

    /// <summary>Shows a field for each stand-in the code needs; one dropped keeps its value for when it comes back.</summary>
    public void UseStandIns(List<PlayStandIns.Slider> needed)
    {
        _standIns.Clear();
        _standIns.AddRange(needed);
        foreach (PlayStandIns.Slider slider in needed)
            Remember(StandInParam(slider));
        Rebuild();
    }

    /// <summary>A value as its field has it now; null for a name that has no field.</summary>
    public Vector4? Value(string name) => _tuned.TryGetValue(name, out float[]? value) ? UiValueFields.AsVector(value) : null;

    /// <summary>A stand-in's value: its field's, or <paramref name="fallback"/> in every channel before it ever had one.</summary>
    public Vector4 StandIn(string name, float fallback) =>
        _tuned.TryGetValue(name, out float[]? value) ? UiValueFields.AsVector(value) : new Vector4(fallback);

    /// <summary>Moves each time a tuned value changes, from its field or from outside.</summary>
    public int Version { get; private set; }

    /// <summary>A value as tuned, every channel; null for a name that has no field.</summary>
    public float[]? Values(string name) => _tuned.GetValueOrDefault(name);

    /// <summary>A value set from outside its field (a handle dragged on the preview): its field's span widened to hold it.</summary>
    public void Set(string name, float[] value)
    {
        if (!_tuned.TryGetValue(name, out float[]? values) || values.Length != value.Length)
            return;
        value.CopyTo(values, 0);
        Version++;
        if (!_fields.TryGetValue(name, out Entity field) || field.IsNull || !field.HasComponent<UiValueField>())
            return;

        ref UiValueField state = ref field.GetComponent<UiValueField>();
        state.Min = MathF.Min(state.Min, value.Min());
        state.Max = MathF.Max(state.Max, value.Max());
        UiValueFields.Set(field, values);
    }

    /// <summary>Replaces the values held outside the fields.</summary>
    public void Hold(Dictionary<string, float[]> values) => _held = values;

    /// <summary>Changes one held value.</summary>
    public void Hold(string name, float[] value) => _held[name] = value;

    /// <summary>Puts the tuned values, and any held, on a material.</summary>
    public void Apply(CanvasMaterial material)
    {
        foreach ((string name, float[] value) in _held)
            material.Set(name, UiValueFields.AsVector(value));
        foreach (MaterialParam param in _declared)
        {
            float[] values = _tuned[param.Name];
            if (param.IsMatrix)
                material.Set(param.Name, UiValueFields.AsMatrix(values, UiValueShape.Of(param)));
            else
                material.Set(param.Name, UiValueFields.AsVector(values));
        }
    }

    /// <summary>
    /// Puts on another build of the stack (a compare's saved one) only the values moved off their defaults, and any
    /// held: what it declares a default for itself keeps that default.
    /// </summary>
    public void ApplyMoved(CanvasMaterial material)
    {
        foreach ((string name, float[] value) in _held)
            material.Set(name, UiValueFields.AsVector(value));
        foreach (MaterialParam param in _declared)
        {
            float[] values = _tuned[param.Name];
            if (param.IsMatrix || (_defaults.TryGetValue(param.Name, out float[]? first) && values.AsSpan().SequenceEqual(first)))
                continue;
            material.Set(param.Name, UiValueFields.AsVector(values));
        }
    }

    /// <summary>Each value's default as its param last declared it.</summary>
    private readonly Dictionary<string, float[]> _defaults = [];

    public void Dispose() => UiLayout.DeleteSubtree(_column.Entity);

    /// <summary>Starts a value on its default the first time it is seen, or when its shape changed.</summary>
    private void Remember(MaterialParam param)
    {
        float[] defaults = UiValueFields.Defaults(param, UiValueShape.Of(param));
        _defaults[param.Name] = defaults;
        if (!_tuned.TryGetValue(param.Name, out float[]? kept) || kept.Length != defaults.Length)
        {
            _tuned[param.Name] = defaults;
            Version++;
        }
    }

    private static MaterialParam StandInParam(PlayStandIns.Slider slider) =>
        new(slider.Name, slider.Channels, false, slider.Default);

    /// <summary>Builds the column again, when what it shows (or how wide it is) has changed.</summary>
    private void Rebuild()
    {
        string shown = $"{_area.Size.X}|" + string.Join(",", _declared.Select(Signature)) + "|" + string.Join(",", _standIns.Select(s => s.Name));
        if (shown == _shown)
            return;
        _shown = shown;

        UiLayout.DeleteChildren(_column.Entity);
        _fields.Clear();
        _colours.Clear();
        float width = MathF.Max(0, _area.Size.X);
        _column.Text("VALUES", UiType.Caption).DimText();
        if (_declared.Count == 0)
            _column.Text("declare a uniform to tune it here", UiType.Small).DimText();
        foreach (MaterialParam param in _declared)
            Add(param, width, null);

        if (_standIns.Count == 0)
            return;
        _column.Text("STAND-INS  (the run, faked)", UiType.Caption).DimText();
        foreach (PlayStandIns.Slider slider in _standIns)
            Add(StandInParam(slider), width, (slider.Min, slider.Max));
    }

    /// <summary>One value's shared setting field, bound so every edit lands in <see cref="_tuned"/>.</summary>
    private void Add(MaterialParam param, float width, (float Min, float Max)? range)
    {
        string name = param.Name;
        Entity field = _column.SettingField(param with { Name = name }, (float[])_tuned[name].Clone(), width, range).Entity;
        _fields[name] = field;
        if (param.Colour)
        {
            _colours[name] = field;
            return;
        }

        if (field.HasComponent<Dropdown>())
        {
            field.OnPicked(value => Tune(name, [value]));
            return;
        }

        field.OnValueChanged((values, _) => Tune(name, (float[])values.Clone()));
    }

    private void Tune(string name, float[] values)
    {
        _tuned[name] = values;
        Version++;
    }

    private static string Signature(MaterialParam param) =>
        $"{param.Name}:{param.Channels}:{param.Rows}:{param.IsInt}:{param.IsBool}:{param.Colour}:{string.Join("/", param.Options ?? [])}";
}
