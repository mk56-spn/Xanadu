using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Every drawn tree's rows with children, level by level, as the canvas stack's <c>levelParents</c> (absolute rows)
/// then one level more holding the rows under no other, with <c>levelStarts</c> (where each level's begin, then the
/// end): what layout walks (layout.slang).
/// </summary>
internal sealed class LevelParents
{
    private readonly List<uint> _parents = [];
    private readonly List<uint> _starts = [];

    public void Send(CanvasMaterial canvasStack, HostLists lists, ArchetypeQuery<ResidentGpu> trees, long frame, uint levels)
    {
        _parents.Clear();
        _starts.Clear();
        for (int level = 0; level < levels; level++)
        {
            _starts.Add((uint)_parents.Count);
            trees.Each(new Gather(level, frame, _parents));
        }

        // One level more: the rows under no other.
        _starts.Add((uint)_parents.Count);
        trees.Each(new GatherTops(frame, _parents));
        _starts.Add((uint)_parents.Count);
        if (_parents.Count == 0)
            _parents.Add(0);
        Set(lists, "levelParents", CollectionsMarshal.AsSpan(_parents));
        Set(lists, "levelStarts", CollectionsMarshal.AsSpan(_starts));
    }

    private static void Set(HostLists lists, string name, ReadOnlySpan<uint> data)
    {
        lists.Size(name, data.Length);
        lists.Set(name, data);
    }

    private readonly struct GatherTops(long frame, List<uint> into) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;
            foreach (int slot in gpu.Tree.Shape.Tops)
                into.Add(gpu.Rows.Base + (uint)slot);
        }
    }

    private readonly struct Gather(int level, long frame, List<uint> into) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;
            foreach (int slot in gpu.Tree.Shape.ParentsAt(level))
                into.Add(gpu.Rows.Base + (uint)slot);
        }
    }
}
