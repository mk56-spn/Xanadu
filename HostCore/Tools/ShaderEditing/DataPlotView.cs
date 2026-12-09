using System.Globalization;
using System.Runtime.InteropServices;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The DATA dock's plot of a watched buffer column: a UI node drawn by <c>editor.data_plot</c> (on the old path its stack
/// of the same name). Up to 64 scalar samples from the reported window bytes go to the look as its
/// <c>plotSamples</c> inbox.
/// </summary>
internal sealed class DataPlotView
{
    private const string Shader = "Assets/Shaders/Editor/data_plot";

    private readonly CanvasMaterial _material = new(Shader);
    private readonly Vector4[] _samples = new Vector4[WatchNodes.WindowRows];
    private readonly UiNode _node;

    /// <summary>The plot as a node filling the rest of <paramref name="parent"/>'s column, hidden until shown.</summary>
    public DataPlotView(UiNode parent) =>
        _node = parent.Rect(Colors.White).Grow().Stretch().With(new UiMaterial(_material)).Hidden();

    public void Show(bool visible) => _node.Hidden(!visible);

    public void Update(byte[] bytes, int rows, BufferLayout layout, int fieldIndex)
    {
        if (layout.Fields.Length == 0)
            return;

        BufferField field = layout.Fields[fieldIndex % layout.Fields.Length];
        int count = Math.Min(rows, _samples.Length);
        float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
        for (int r = 0; r < count; r++)
        {
            int at = r * layout.Stride + field.Offset;
            float v = at + 4 <= bytes.Length ? ReadFloat(bytes.AsSpan(at, 4), field.Kind) : 0f;
            if (!float.IsFinite(v)) v = 0f;
            _samples[r] = new Vector4(v, r, 0, 0);
            if (v < lo) lo = v;
            if (v > hi) hi = v;
        }
        if (!float.IsFinite(lo) || !float.IsFinite(hi))
            (lo, hi) = (0f, 1f);
        else if (MathF.Abs(hi - lo) < 1e-5f)
            (lo, hi) = (lo - 1f, hi + 1f);

        _material.Lists.Set<Vector4>("plotSamples", _samples.AsSpan(0, _samples.Length));
        _material.Set("count", count);
        _material.Set("lo", lo);
        _material.Set("hi", hi);
        _material.Set("kind", count <= 16 ? 1f : 0f);
    }

    private static float ReadFloat(ReadOnlySpan<byte> bytes, ScalarKind kind) => kind switch
    {
        ScalarKind.Uint => MemoryMarshal.Read<uint>(bytes),
        ScalarKind.Int => MemoryMarshal.Read<int>(bytes),
        ScalarKind.Bool => MemoryMarshal.Read<uint>(bytes) != 0 ? 1f : 0f,
        _ => MemoryMarshal.Read<float>(bytes),
    };

}
