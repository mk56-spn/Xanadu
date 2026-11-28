using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Timeline;

/// <summary>
/// What the pointer was on, as the timeline stack worked it out (Assets/Shaders/Engine/timeline/pick.slang) for the
/// pointer at <see cref="Tested"/>: the parts of the panel it was in, the lane under it, and the item a press there
/// takes among the fixed items and among the lane's, each with the part of a span it took (those items as they were
/// then, so an owner's handle still names them); and, for the box at <see cref="Box"/>, every selectable item it touches.
/// </summary>
public sealed record TimelineAnswer(
    uint Bands,
    int Lane,
    (TimelineItem Item, TimelineGrabPart Part)? Fixed,
    (TimelineItem Item, TimelineGrabPart Part)? OnLane,
    Vector2 Tested,
    Rect2 Box,
    List<object> Covered)
{
    public const uint Panel = 1, Scrub = 2, TimeBar = 4, RowBar = 8, Body = 16;

    public bool In(uint band) => (Bands & band) != 0;
}

/// <summary>
/// The stack's side of picking: each frame the scene's items go up as the stack's <c>pickables</c> with the pointer and
/// the panel's parts, and the answer that comes back names items by their place in what went up then, so the items
/// sent are kept until the answer about them is read.
/// </summary>
internal sealed class TimelinePicks
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pickable(Vector4 Time, Vector4 Area, uint Lane, uint Group, uint Shape, uint Spare);

    private const uint None = 0xFFFFFFFF, Span = 1, Selectable = 2;

    /// <summary>The items sent, a ring long enough to outlast the frames a report takes to come back.</summary>
    private readonly List<TimelineItem>[] _sent = [.. Enumerable.Range(0, 8).Select(_ => new List<TimelineItem>())];
    private readonly List<Pickable> _pickables = [];
    private readonly Dictionary<int, uint> _groups = [];
    private uint _stamp;
    private TimelineAnswer? _answer;

    public void Ask(CanvasMaterial material, TimelineScene scene, Vector2 pointer, Rect2 box)
    {
        _stamp++;
        List<TimelineItem> kept = _sent[_stamp % _sent.Length];
        kept.Clear();
        kept.AddRange(scene.Items);
        _pickables.Clear();
        _groups.Clear();
        foreach (TimelineItem item in scene.Items)
        {
            if (!_groups.TryGetValue(item.Group, out uint rank))
                _groups[item.Group] = rank = (uint)_groups.Count;
            Rect2 a = item.Area;
            _pickables.Add(new Pickable(
                new Vector4((float)item.FromMs, (float)item.ToMs, item.Reach, item.Size),
                new Vector4(a.Position.X, a.Position.Y, a.End.X, a.End.Y),
                item.Lane < 0 ? 0 : (uint)item.Lane + 1,
                rank,
                (item.Shape == TimelineItemShape.Span ? Span : 0) | (item.Role == TimelineItemRole.Selectable ? Selectable : 0),
                0));
        }

        if (_pickables.Count == 0)
            _pickables.Add(default);
        material.Lists.Size("pickables", _pickables.Count);
        material.Lists.Set<Pickable>("pickables", CollectionsMarshal.AsSpan(_pickables));
        material.Set("pickableCount", scene.Items.Count);
        material.Lists.Size("covered", scene.Items.Count + 1);
        material.Set("pointer", pointer);
        material.Set("box", Edges(box));
        material.Set("stamp", (int)_stamp);
        material.Set("panel", Edges(scene.Panel));
        material.Set("scrubBand", Edges(scene.ScrubBand));
        material.Set("timeBar", scene.TimeBar is { } bar && TimelineTimeBar.Shows(scene.Axis, scene.DurationMs) ? Edges(bar.Hit) : Vector4.Zero);
        TimelineLanes lanes = scene.Lanes ?? default;
        material.Set("rowBar", scene.Lanes is { HasBar: true } ? Edges(lanes.BarHit) : Vector4.Zero);
        material.Set("body", Edges(lanes.Body));
        material.Set("labels", Edges(lanes.Labels));
        material.Set("rows", new Vector4(lanes.RowHeight, lanes.First, lanes.Visible, lanes.Count));
    }

    /// <summary>The answer the stack last sent back, made once per report.</summary>
    public TimelineAnswer? Read(CanvasMaterial material)
    {
        if (!material.Reports.TryGetValue("picked", out byte[]? bytes) || bytes.Length < 64)
            return _answer;
        ReadOnlySpan<uint> p = MemoryMarshal.Cast<byte, uint>(bytes);
        uint stamp = p[8 + 2];
        if (_answer is not null && stamp == _answerStamp)
            return _answer;

        _answerStamp = stamp;
        List<TimelineItem> items = _sent[stamp % _sent.Length];
        var covered = new List<object>();
        if (material.Reports.TryGetValue("covered", out byte[]? hit))
        {
            ReadOnlySpan<uint> c = MemoryMarshal.Cast<byte, uint>(hit);
            for (int k = 1; c.Length > 0 && k <= Math.Min((int)c[0], c.Length - 1); k++)
                if (c[k] < items.Count && !covered.Contains(items[(int)c[k]].Ref))
                    covered.Add(items[(int)c[k]].Ref);
        }

        _answer = new TimelineAnswer(
            p[0],
            p[1] == None ? -1 : (int)p[1],
            Winner(items, p[4], p[6]),
            Winner(items, p[5], p[7]),
            new Vector2(BitConverter.UInt32BitsToSingle(p[12]), BitConverter.UInt32BitsToSingle(p[13])),
            Box(p),
            covered);
        return _answer;
    }

    private uint _answerStamp = None;

    private static (TimelineItem, TimelineGrabPart)? Winner(List<TimelineItem> items, uint index, uint part) =>
        index < items.Count ? (items[(int)index], (TimelineGrabPart)part) : null;

    private static Rect2 Box(ReadOnlySpan<uint> p)
    {
        float x = BitConverter.UInt32BitsToSingle(p[14]), y = BitConverter.UInt32BitsToSingle(p[15]);
        float z = BitConverter.UInt32BitsToSingle(p[8]), w = BitConverter.UInt32BitsToSingle(p[9]);
        return new Rect2(new Vector2(x, y), new Vector2(z - x, w - y));
    }

    private static Vector4 Edges(Rect2 r) => new(r.Position.X, r.Position.Y, r.End.X, r.End.Y);
}
