using System.Collections.Generic;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The PERF panel (<c>ide.perf</c>) across the bridge: its lines (<see cref="Lines"/>: the passes, then the picked one's
/// statistics) and, while it shows, up to eight passes' histories (<see cref="PerfTracker.HistoryLength"/> slots each),
/// which its lanes are drawn from on the GPU.
/// </summary>
internal sealed class IdePerfLink
{
    private const int MostLanes = 8;

    /// <summary>The panel's flags: every pass is timed; timings are pinned.</summary>
    public const uint PerPass = 1, Pinned = 2;

    private static readonly InboxId<float> HistoryInbox = new("idePerfHistory");
    private static readonly InboxId<Vector4> ColoursInbox = new("idePerfColours");
    private static readonly Color[] LanePalette =
    [
        Palette.Cyan, Palette.Lime, Palette.Gold, Palette.Pink,
        new("#7ab8ff"), new("#ff9b6a"), new("#c084fc"), new("#5eead4"),
    ];

    private readonly float[] _history = new float[MostLanes * PerfTracker.HistoryLength];
    private int _lanes;

    public IdeLinesLink Lines { get; } = new("idePerf");

    public static Color ColourOf(int lane) => LanePalette[lane % LanePalette.Length];

    /// <summary>The lanes of <paramref name="passes"/>, the ring's newest slot and the picked pass's place (-1: none).</summary>
    public void Show(List<PerfTracker.PassPerf> passes, int head, int picked)
    {
        _lanes = Math.Min(passes.Count, MostLanes);
        for (int i = 0; i < _lanes; i++)
            passes[i].History.CopyTo(_history, i * PerfTracker.HistoryLength);
        Lines.More = ((uint)passes.Count, (uint)_lanes, (uint)head, (uint)(picked + 1));
    }

    public void Restart() => Lines.Restart();

    public void Read(IGpuBridge bridge) => Lines.Read(bridge);

    public void Send(IGpuBridge bridge)
    {
        Lines.Send(bridge);
        if (!Lines.Shows)
            return;
        int slots = _lanes * PerfTracker.HistoryLength;
        _history.AsSpan(0, slots).CopyTo(bridge.WriteInbox(HistoryInbox, slots));
        Span<Vector4> colours = bridge.WriteInbox(ColoursInbox, MostLanes);
        for (int i = 0; i < MostLanes; i++)
            colours[i] = new Vector4(ColourOf(i).R, ColourOf(i).G, ColourOf(i).B, 1f);
    }
}
