using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Every drawn tree's rows with children, level by level, as the canvas stack's <c>levelParents</c> (absolute rows)
/// with <c>levelStarts</c> (where each level's begin, then the end), and <c>mostParents</c>, the most at any level: a
/// system working through children together runs that many workgroups a level (children.slang).
/// </summary>
internal sealed class LevelParents
{
    private readonly List<uint> _parents = [];
    private readonly List<uint> _starts = [];

    public void Send(CanvasMaterial canvasStack, HostLists lists, ArchetypeQuery<ResidentGpu> trees, long frame, uint levels)
    {
        _parents.Clear();
        _starts.Clear();
        int most = 0;
        for (int level = 0; level < levels; level++)
        {
            int from = _parents.Count;
            _starts.Add((uint)from);
            trees.Each(new Gather(level, frame, _parents));
            most = Math.Max(most, _parents.Count - from);
        }

        _starts.Add((uint)_parents.Count);
        if (_parents.Count == 0)
            _parents.Add(0);
        Set(lists, "levelParents", CollectionsMarshal.AsSpan(_parents));
        Set(lists, "levelStarts", CollectionsMarshal.AsSpan(_starts));
        canvasStack.Set("mostParents", most);
    }

    private static void Set(HostLists lists, string name, ReadOnlySpan<uint> data)
    {
        lists.Size(name, data.Length);
        lists.Set(name, data);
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
