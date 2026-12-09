using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The PERF dock's lanes: a UI node drawn by <c>editor.perf_lanes</c> (on the old path its stack of the same name), handed
/// up to 8 passes' 10 s GPU timing histories (600 slots, a sixtieth of a second each) as the look's inboxes.
/// </summary>
internal sealed class PerfLanesView
{
    public const int MaxLanes = 8;
    private const string Shader = "Assets/Shaders/Editor/perf_lanes";

    private static readonly Color[] LanePalette =
    [
        Palette.Cyan, Palette.Lime, Palette.Gold, Palette.Pink,
        new("#7ab8ff"), new("#ff9b6a"), new("#c084fc"), new("#5eead4"),
    ];

    private readonly CanvasMaterial _material = new(Shader);
    private readonly float[] _history = new float[MaxLanes * PerfTracker.HistoryLength];
    private readonly Vector4[] _colours = new Vector4[MaxLanes];
    private readonly float[] _marks = new float[MaxLanes];
    private readonly float[] _sorted = new float[PerfTracker.HistoryLength];

    /// <summary>The lanes as a node filling <paramref name="slot"/>, drawn by the material.</summary>
    public PerfLanesView(UiNode slot) =>
        slot.Rect(Colors.White).Grow().Stretch().With(new UiMaterial(_material));

    public static Color ColourOf(int index) => LanePalette[index % LanePalette.Length];

    public void Update(IReadOnlyList<PerfTracker.PassPerf> passes, int head, int selectedIndex)
    {
        int count = Math.Min(passes.Count, MaxLanes);
        for (int i = 0; i < count; i++)
        {
            PerfTracker.PassPerf pass = passes[i];
            int offset = i * PerfTracker.HistoryLength;
            Array.Copy(pass.History, 0, _history, offset, PerfTracker.HistoryLength);
            _marks[i] = Mark(pass.History);
            Color c = ColourOf(i);
            _colours[i] = new Vector4(c.R, c.G, c.B, 1f);
        }

        _material.Lists.Set<float>("perfHistory", _history.AsSpan());
        _material.Lists.Set<Vector4>("perfColours", _colours.AsSpan());
        _material.Lists.Set<float>("perfMarks", _marks.AsSpan());
        _material.Set("laneCount", count);
        _material.Set("head", head);
        _material.Set("selected", selectedIndex);
    }

    /// <summary>
    /// The lane's ms line: a round value (1, 2 or 5 a power of ten) just over what the pass usually takes (the 95th
    /// percentile of the history, so a lone spike doesn't move it), drawn halfway up; the lane's top is twice it, which
    /// leaves headroom above the trace before anything clips.
    /// </summary>
    private float Mark(float[] history)
    {
        Array.Copy(history, _sorted, history.Length);
        Array.Sort(_sorted);
        float usual = MathF.Max(_sorted[(int)(_sorted.Length * 0.95f)] * 1.2f, 0.001f);
        float power = MathF.Pow(10, MathF.Floor(MathF.Log10(usual)));
        foreach (float step in (ReadOnlySpan<float>)[1, 2, 5, 10])
        {
            if (usual <= step * power)
                return step * power;
        }

        return 10 * power;
    }
}
