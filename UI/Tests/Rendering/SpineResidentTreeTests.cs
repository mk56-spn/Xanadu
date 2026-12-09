using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class SpineResidentTreeTests
{
    /// <summary>A host tree as the tee sees it: slots from a free stack, columns of its own.</summary>
    private sealed class Reads : IResidentTree
    {
        private readonly Stack<int> _free = [];
        private readonly Dictionary<string, IResidentColumn> _columns = [];
        private int _count;

        public int Add(Handle item)
        {
            int slot = _free.Count > 0 ? _free.Pop() : _count++;
            foreach (IResidentColumn column in _columns.Values)
            {
                column.Grow(_count);
                column.Reset(slot);
            }
            return slot;
        }

        public void Remove(int slot)
        {
            foreach (IResidentColumn column in _columns.Values)
                column.Reset(slot);
            _free.Push(slot);
        }

        public void SetParent(int slot, int parent) { }
        public void SetPaint(int slot, in ResidentPaint paint) { }

        public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged
        {
            if (_columns.TryGetValue(name, out IResidentColumn? had))
                return (ResidentColumn<T>)had;
            var column = new ResidentColumn<T>(name, rest);
            column.Grow(Math.Max(_count, 1));
            _columns[name] = column;
            return column;
        }

        public void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z) { }
        public Vector2 Pointer { set { } }
        public uint Presses { set { } }
        public ResidentHit Hit => ResidentHit.None;
        public long Frame => 0;
        public long LaidFrame => -1;
        public bool TryLaid(int slot, out Vector4 box, out Vector2 position) { box = default; position = default; return false; }
        public bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested) { pointer = default; tested = default; return false; }
    }

    [Test]
    public void NoFrameSendsTwoRowsForOneEntity()
    {
        var bridge = new GpuBridgeChannel();
        var trees = new SpineResidentTrees(bridge);
        SpineResidentTree spine = trees.Take();
        var tee = new ResidentTee(new Reads(), spine);
        ResidentColumn<Vector4> boxes = tee.Column(ResidentColumns.Boxes, Vector4.Zero);
        var random = new Random(7);
        var live = new List<int>();

        for (int frame = 1; frame <= 400; frame++)
        {
            for (int op = random.Next(12); op > 0; op--)
            {
                int pick = random.Next(4);
                if (pick == 0 || live.Count == 0)
                    live.Add(tee.Add(new Handle((ulong)random.Next(1, 1000))));
                else if (pick == 1)
                {
                    int at = random.Next(live.Count);
                    tee.Remove(live[at]);
                    live.RemoveAt(at);
                }
                else if (pick == 2)
                    boxes.Set(live[random.Next(live.Count)], new Vector4(random.Next(100)));
                else
                    tee.SetParent(live[random.Next(live.Count)], random.Next(2) == 0 ? ResidentTree.NoParent : live[random.Next(live.Count)]);
            }

            tee.SetOrder(live.ToArray(), new int[live.Count]);
            trees.Flush(frame);
            foreach (StagedInbox inbox in bridge.TakeStagedInboxes())
            {
                if (inbox.Name != "uiRows")
                    continue;
                ReadOnlySpan<SpineUiRowUpdate> rows = MemoryMarshal.Cast<byte, SpineUiRowUpdate>(inbox.Bytes.Span);
                var seen = new HashSet<uint>();
                foreach (SpineUiRowUpdate row in rows)
                    Assert.That(seen.Add(row.EntityId), Is.True, $"frame {frame}: entity {row.EntityId} sent twice");
            }
        }
    }
}
