using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A widget a scene spawned, as the running world has it: which of the scene's entities it is, its rect and draw order (0: not visible), and its <c>Box</c>, <c>Stack</c> and <c>Position</c>.</summary>
internal readonly record struct SceneWidget(uint Entity, string Scene, int Number, uint Shape, Vector4 Rect, uint Order, Vector2 MinSize, Vector2 Padding)
{
    public bool Stacked { get; init; }
    public bool Horizontal { get; init; }
    public bool Free { get; init; }

    /// <summary>What of its parent, and of itself, its <c>Position</c> measures from.</summary>
    public Vector2 Anchor { get; init; }
}

/// <summary>
/// Where the running world laid out every widget its <c>scene</c> blocks spawned, for the UI section. The rows of the
/// components that say so are read back one kind after the other (<see cref="SpineDataRead"/>), round and round while
/// <see cref="Wanted"/>; a round done is the new <see cref="All"/>, and <see cref="Rounds"/> counts them.
/// </summary>
internal sealed class SpineSceneWidgets
{
    private readonly SpineDataRead _read = new();
    private readonly Dictionary<string, List<Row>> _rows = [];
    private SpinePlan? _plan;
    private string[] _kinds = [];
    private string? _box, _stack, _position;
    private int _at;

    /// <summary>An entity's id and a component's fields, each up to four words.</summary>
    private readonly record struct Row(uint Entity, Dictionary<string, uint[]> Fields);

    /// <summary>Whether the UI section shows; it takes DATA's place, whose rows come the same way.</summary>
    public bool Wanted { get; set; }

    /// <summary>The widgets as the last round found them.</summary>
    public IReadOnlyList<SceneWidget> All { get; private set; } = [];

    /// <summary>How many rounds were read.</summary>
    public int Rounds { get; private set; }

    /// <summary>Whether a held world has to run its frame again to answer.</summary>
    public bool Requests => Wanted && _read.Requests;

    /// <summary>The world was started again: what was read is of the old one.</summary>
    public void Forget() => (All, _at) = ([], 0);

    /// <summary>What the plan calls a kind that places widgets or numbers a scene's entities, by its own name; null when it has none.</summary>
    public string? KindOf(string name) => _kinds.FirstOrDefault(k => Bare(k) == name);

    public void Read(IGpuBridge bridge, SpinePlan plan, long runs, WorldRun run)
    {
        if (!ReferenceEquals(plan, _plan))
            Find(plan);
        string? kind = Wanted && _at < _kinds.Length ? _kinds[_at] : null;
        _read.Watch(kind, plan);
        _read.Read(bridge, plan, runs, run);
        if (kind is null || _read.Name != kind || _read is not { Bytes: { } bytes, Slot: { } slot })
            return;
        _rows[kind] = Rows(bytes, slot.Layout);
        _at = (_at + 1) % _kinds.Length;
        if (_at == 0)
            (All, Rounds) = (Joined(), Rounds + 1);
    }

    /// <summary>The kinds to read: the scenes' numbers and the layout's own components, known by their fields as another module may use their names.</summary>
    private void Find(SpinePlan plan)
    {
        // A world that goes on in a new plan has the widgets it had.
        (_plan, _at) = (plan, 0);
        _rows.Clear();
        string? Kind(string name, params string[] fields) =>
            plan.Components.FirstOrDefault(c => Bare(c.Name) == name && fields.All(c.Fields.ContainsKey))?.Name;
        (_box, _stack, _position) = (Kind("Box", "rect", "order", "minSize"), Kind("Stack", "direction", "gap"), Kind("Position", "offset"));
        string[] scenes = [.. plan.Components.Select(c => c.Name).Where(n => Bare(n).StartsWith(SceneBlocks.NumberPrefix, StringComparison.Ordinal))];
        _kinds = _box is null || scenes.Length == 0 ? [] : [.. scenes, .. new[] { _stack, _position, _box }.OfType<string>()];
        if (_kinds.Length == 0)
            Forget();
    }

    private List<SceneWidget> Joined()
    {
        Dictionary<uint, Dictionary<string, uint[]>> boxes = Of(_box), stacks = Of(_stack);
        Dictionary<uint, Dictionary<string, uint[]>> placed = Of(_position);
        var widgets = new List<SceneWidget>();
        foreach (string scene in _kinds.Where(k => Bare(k).StartsWith(SceneBlocks.NumberPrefix, StringComparison.Ordinal)))
        {
            foreach (Row row in _rows[scene])
            {
                if (!boxes.TryGetValue(row.Entity, out Dictionary<string, uint[]>? box))
                    continue;
                uint[] rect = box["rect"], size = box["minSize"];
                uint padding = box.TryGetValue("padding", out uint[]? halves) ? halves[0] : 0;
                bool stacked = stacks.TryGetValue(row.Entity, out Dictionary<string, uint[]>? stack);
                widgets.Add(new SceneWidget(row.Entity, Bare(scene)[SceneBlocks.NumberPrefix.Length..], (int)row.Fields["number"][0], row.Fields["shape"][0],
                    new Vector4(F(rect[0]), F(rect[1]), F(rect[2]), F(rect[3])), box["order"][0], new Vector2(F(size[0]), F(size[1])),
                    new Vector2((float)BitConverter.UInt16BitsToHalf((ushort)padding), (float)BitConverter.UInt16BitsToHalf((ushort)(padding >> 16))))
                {
                    Stacked = stacked,
                    Horizontal = stacked && stack!["direction"][0] != 0,
                    Free = placed.TryGetValue(row.Entity, out Dictionary<string, uint[]>? place),
                    Anchor = place is not null && place.TryGetValue("anchor", out uint[]? anchor) ? new Vector2(F(anchor[0]), F(anchor[1])) : default,
                });
            }
        }

        widgets.Sort((a, b) => a.Order.CompareTo(b.Order));
        return widgets;

        Dictionary<uint, Dictionary<string, uint[]>> Of(string? kind) => kind is null ? [] : _rows[kind].ToDictionary(r => r.Entity, r => r.Fields);
        static float F(uint word) => BitConverter.UInt32BitsToSingle(word);
    }

    private static List<Row> Rows(byte[] bytes, BufferLayout layout)
    {
        var rows = new List<Row>();
        for (int at = 0; at + layout.Stride <= bytes.Length; at += layout.Stride)
        {
            ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan(at, layout.Stride));
            var fields = new Dictionary<string, uint[]>(StringComparer.Ordinal);
            foreach (BufferField f in layout.Fields)
                fields[f.Name] = words.Slice(f.Offset / 4, f.Columns).ToArray();
            rows.Add(new Row(words[0], fields));
        }

        return rows;
    }

    private static string Bare(string name) => name[(name.LastIndexOf('.') + 1)..];
}
