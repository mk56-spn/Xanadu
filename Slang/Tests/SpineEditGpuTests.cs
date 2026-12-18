using System;
using System.Linq;
using System.Numerics;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// World edits and their undo journal on the GPU (<see cref="SpineEdits"/>, Docs/engine.md step 4): an IDE build's edit
/// step carries out rows of its inbox before the frame's systems, and undo and redo put back exactly what an edit replaced.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineEditGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // A root r with children a and b, b following a; each frame every entity with a Pos reports itself at its id:
    // (1, its x as bits, red or not, its parent's id + 1), and who it follows (+ 1). GPU ids start high, so a row is an
    // id's low byte (the test's few entities never share one).
    private const string Source = """
        component Pos { float2 at; }
        tag Red;
        link component Follows { Entity target; }
        outbox uint4 seen[256];
        outbox uint4 follows[256];
        outbox uint4 ids[1];

        system setup once {
            list uint built[4];
            if (built[0] == 0u) {
                built[0] = 1u;
                let r = spawn;
                let a = spawn;
                let b = spawn;
                add Pos(at: float2(1.0, 0.0)) to r;
                add Pos(at: float2(2.0, 0.0)) to a;
                add Pos(at: float2(3.0, 0.0)) to b;
                add child a to r;
                add child b to r;
                add Follows(target: a) to b;
                built[1] = r.id;
                built[2] = a.id;
                built[3] = b.id;
            }
            ids[0] = uint4(built[1], built[2], built[3], 0u);
        }

        system clear each i < 256 {
            seen[i] = uint4(0u, 0u, 0u, 0u);
            follows[i] = uint4(0u, 0u, 0u, 0u);
        }

        system report after clear each entity e (in Pos p) {
            uint at = e.id & 255u;
            uint parent = parentOf(e) is none ? 0u : parentOf(e).id + 1u;
            seen[at] = uint4(1u, asuint(p.at.x), has<Red>(e) ? 1u : 0u, parent);
            if (has<Follows>(e)) follows[at] = uint4(get<Follows>(e).target.id + 1u, 0u, 0u, 0u);
        }
        """;

    [Test]
    public void ASetUndoesAndRedoes()
    {
        Run(w =>
        {
            (uint _, uint a, uint _) = w.Ids;
            w.Frame(SpineEdit.Set(a, "Pos", "at", new Vector4(5f, 0f, 0f, 0f)));
            Assert.That(w.X(a), Is.EqualTo(5f), "set");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.X(a), Is.EqualTo(2f), "undone");
            Assert.That(w.Status!.Value.CanRedo, Is.True);
            w.Frame(SpineEdit.Redo());
            Assert.That(w.X(a), Is.EqualTo(5f), "redone");
            Assert.That(w.Status!.Value.Last, Is.EqualTo(SpineEdits.EditStatus.Ok));
        });
    }

    [Test]
    public void ADeleteTakesTheSubtreeAndUndoPutsItAllBack()
    {
        Run(w =>
        {
            (uint r, uint a, uint b) = w.Ids;
            w.Frame(SpineEdit.Delete(r));
            Assert.That(w.Alive(r) || w.Alive(a) || w.Alive(b), Is.False, "the root and its children are gone");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.Alive(r) && w.Alive(a) && w.Alive(b), Is.True, "all back, with their ids");
            Assert.That(w.Parent(a), Is.EqualTo(r + 1u), "a under r again");
            Assert.That(w.Parent(b), Is.EqualTo(r + 1u), "b under r again");
            Assert.That(w.Follows(b), Is.EqualTo(a + 1u), "b follows a again");
            Assert.That(w.X(b), Is.EqualTo(3f), "b's values back");
        });
    }

    [Test]
    public void ADuplicateCopiesTheSubtreeWithLinksInsideRemapped()
    {
        Run(w =>
        {
            (uint r, uint a, uint b) = w.Ids;
            w.Frame(SpineEdit.Duplicate(r));
            uint copy = w.Status!.Value.LastId;
            Assert.That(w.Alive(copy) && copy != r, Is.True, "a new root");
            uint[] kids = [.. Enumerable.Range(0, 256).Select(i => (r & ~255u) + (uint)i).Where(i => w.Alive(i) && w.Parent(i) == copy + 1u)];
            Assert.That(kids, Has.Length.EqualTo(2), "two copied children under the copy");
            uint copyA = kids.Single(i => w.X(i) == 2f), copyB = kids.Single(i => w.X(i) == 3f);
            Assert.That(w.Follows(copyB), Is.EqualTo(copyA + 1u), "the copy of b follows the copy of a");
            Assert.That(w.Follows(b), Is.EqualTo(a + 1u), "the original is untouched");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.Alive(copy) || w.Alive(copyA) || w.Alive(copyB), Is.False, "undo takes the copy away");
            Assert.That(w.Alive(r), Is.True);
        });
    }

    [Test]
    public void AReparentIntoItsOwnSubtreeIsRefused()
    {
        Run(w =>
        {
            (uint r, uint a, uint b) = w.Ids;
            w.Frame(SpineEdit.Reparent(r, a));
            Assert.That(w.Status!.Value.Last, Is.EqualTo(SpineEdits.EditStatus.Cycle));
            Assert.That(w.Parent(r), Is.EqualTo(0u));
            w.Frame(SpineEdit.Reparent(b, a));
            Assert.That(w.Parent(b), Is.EqualTo(a + 1u), "b moved under a");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.Parent(b), Is.EqualTo(r + 1u), "back under r");
        });
    }

    [Test]
    public void TagsAndComponentsAddAndRemoveAndUndo()
    {
        Run(w =>
        {
            (uint _, uint a, uint b) = w.Ids;
            w.Frame(SpineEdit.Tag(a, "Red", true));
            Assert.That(w.Red(a), Is.True);
            w.Frame(SpineEdit.Component(b, "Follows", false));
            Assert.That(w.Follows(b), Is.EqualTo(0u));
            w.Frame(SpineEdit.Undo());
            Assert.That(w.Follows(b), Is.EqualTo(a + 1u), "the link is back with its target");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.Red(a), Is.False);
        });
    }

    [Test]
    public void ADragsMovesUndoAsOneStep()
    {
        Run(w =>
        {
            (uint _, uint a, uint _) = w.Ids;
            for (int i = 1; i <= 5; i++)
                w.Frame(SpineEdit.Move(a, "Pos", "at", new Vector4(10f + i, 0f, 0f, 0f), group: 7));
            Assert.That(w.X(a), Is.EqualTo(15f));
            Assert.That(w.Status!.Value.Count, Is.EqualTo(1u), "one journal entry for the drag");
            w.Frame(SpineEdit.Undo());
            Assert.That(w.X(a), Is.EqualTo(2f), "back to before the drag");
        });
    }

    [Test]
    public void SeveralEditsInOneFrameSeeEachOther()
    {
        Run(w =>
        {
            (uint _, uint a, uint _) = w.Ids;
            w.Frame(SpineEdit.Set(a, "Pos", "at", new Vector4(6f, 0f, 0f, 0f)), SpineEdit.Tag(a, "Red", true), SpineEdit.Undo());
            Assert.That(w.X(a), Is.EqualTo(6f));
            Assert.That(w.Red(a), Is.False, "the undo took the newest, the tag");
            Assert.That(w.Status!.Value, Has.Property("Edits").EqualTo(3u));
        });
    }

    private static void Run(Action<EditWorld> body)
    {
        SpinePlan plan = SpineBackend.Compile([("edit.xs", Source)], guardLoops: true);
        Assert.That(SpineEdits.In(plan), Is.True, "an IDE build takes edits");
        GpuSpine.Require().Run(device =>
        {
            using var w = new EditWorld(device, plan);
            w.Frame();
            w.Frame();
            body(w);
            return 0;
        });
    }

    /// <summary>A world of the plan, run a frame at a time with edit rows, its outboxes read after each.</summary>
    private sealed class EditWorld : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly SpinePlan _plan;
        private readonly ISpineWorld _world;
        private readonly Texture _target;
        private readonly OutboxId<Row> _seen = new("seen"), _follows = new("follows"), _ids = new("ids");
        private readonly OutboxId<uint> _status = new(SpineEdits.Outbox);
        private Row[] _rows = [], _links = [];
        private long _run;

        public EditWorld(GraphicsDevice device, SpinePlan plan)
        {
            (_device, _plan) = (device, plan);
            _world = SpineWorlds.Create(device);
            _world.Load(plan);
            _target = Texture.Create2D(device, "spine:edit-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            foreach (string name in new[] { "seen", "follows", "ids" })
                _world.Bridge.ReadOutbox(new OutboxId<Row>(name));
            _world.Bridge.ReadOutbox(_status);
        }

        public (uint R, uint A, uint B) Ids
        {
            get
            {
                Row ids = _world.Bridge.ReadOutbox(_ids)[0];
                return (ids.X, ids.Y, ids.Z);
            }
        }

        public SpineEdits.Status? Status => SpineEdits.StatusOf(_world.Bridge.ReadOutbox(_status));

        public void Frame(params SpineEdit[] edits)
        {
            uint[] rows = SpineEdits.Rows(_plan, edits);
            Assert.That(rows, Has.Length.EqualTo(edits.Length * SpineEdits.RowWords), "every edit names what the plan has");
            if (rows.Length > 0)
                rows.CopyTo(_world.Bridge.WriteInbox(new InboxId<uint>(SpineEdits.Inbox), rows.Length));
            CommandBuffer commands = _device.AcquireCommandBuffer();
            _world.RunFrame(commands, _target, _run, _run - 1, new SpineClock((uint)_run, _run / 240f, 1f / 240f, 0f));
            _device.WaitForFence(_device.SubmitAndAcquireFence(commands));
            _world.Listen(_run++);
            _rows = _world.Bridge.ReadOutbox(_seen).ToArray();
            _links = _world.Bridge.ReadOutbox(_follows).ToArray();
        }

        public bool Alive(uint id) => _rows[id & 255u].X == 1u;
        public float X(uint id) => BitConverter.UInt32BitsToSingle(_rows[id & 255u].Y);
        public bool Red(uint id) => _rows[id & 255u].Z == 1u;
        public uint Parent(uint id) => _rows[id & 255u].W;
        public uint Follows(uint id) => _links[id & 255u].X;

        public void Dispose()
        {
            _target.Dispose();
            _world.Dispose();
        }
    }
}
