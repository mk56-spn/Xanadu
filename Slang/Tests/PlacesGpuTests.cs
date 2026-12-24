using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>Children carried by their parents (<c>engine.place</c>): how deep, how many, and what happens when the tree changes.</summary>
[TestFixture]
public sealed class PlacesGpuTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string World = """
        using engine.place as place;
        singleton Probe { uint frame; float x; float y; float z; float size; uint things; uint wrong; }
        singleton Game { Entity root; Entity other; Entity tip; }
        component Number { uint n; }
        tag Tip;
        prefab Root { place.Position; place.Rotation; place.Scale; }
        prefab Part { place.Position; place.Rotation; place.Scale; place.Local; Number; }
        void Counted() { Probe.frame++; Probe.things = Count<Number>(); }

        """;

    private const string Look = """
        void Look(Tip, in place.Position p, in place.Scale s) { Probe.x = p.position.x; Probe.y = p.position.y; Probe.z = p.position.z; Probe.size = s.scale; }

        """;

    private static uint[] Run(string game, int frames) => FrameProbe.Run(SpineBackend.CompileFrames(SpineModules.ResolveImports([("places.xs", World + game)], Path.Combine(ShippedLibrary.Path, "..", "Spine"))), frames);

    private static float[] Tip(uint[] probe) => [.. probe[1..5].Select(System.BitConverter.UInt32BitsToSingle)];

    private const string Chain = """
        void Start()
        {
            Game.root = cmd.Spawn(Root, place.Position(float3(10, 0, 0)));
            Entity on = Game.root;
            for (uint i = 0; i < 60; i++) on = cmd.SpawnChild(on, Part, place.Local(position: float3(1, 0, 0)));
            cmd.Add(on, Tip);
            Game.tip = on;
        }
        """;

    [Test]
    public void ADeepChainGoesWithItsRootInOneFrame() =>
        Assert.That(Tip(Run(Look + Chain + """
            void Frame() { Move(); place.Follow(); Look(); Counted(); }
            void Move() { if (Probe.frame == 2) at<place.Position>(Game.root.id)->position = float3(-5, 7, 1); }
            """, 3)), Is.EqualTo(new float[] { 55, 7, 1, 1 }));

    [Test]
    public void ATurnAndASizeReachTheEndOfAChain()
    {
        float[] tip = Tip(Run(Look + Chain + """
            void Frame() { Move(); place.Follow(); Look(); Counted(); }
            void Move() { at<place.Rotation>(Game.root.id)->rotation = place.turned(float3(0, 0, 1.5707963)).rotation; at<place.Scale>(Game.root.id)->scale = 0.5; }
            """, 2));
        Assert.That(tip, Is.EqualTo(new float[] { 10, 30, 0, 0.5f }).Within(0.001f));
    }

    [Test]
    public void ManyChildrenOfOneParentAllFollow()
    {
        uint[] probe = Run("""
            void Start() { Make(); Fill(); }
            void Make() { Game.root = cmd.Spawn(Root); }
            [Threads(5000)] void Fill(uint i) { cmd.SpawnChild(Game.root, Part, Number(i), place.Local(position: float3(float(i), 0, 0))); }
            void Frame() { Move(); place.Follow(); Check(); Counted(); }
            void Move(Entity e, ref place.Position p, !place.Local) { p.position.y += 2; }
            void Check(in place.Position p, in Number n) { if (any(p.position != float3(float(n.n), 2 * float(Probe.frame + 1), 0))) Probe.wrong++; }
            """, 4);
        Assert.That((probe[5], probe[6]), Is.EqualTo((5000u, 0u)));
    }

    private const string Two = """
        void Start()
        {
            Game.root = cmd.Spawn(Root, place.Position(float3(10, 0, 0)));
            Game.other = cmd.Spawn(Root, place.Position(float3(100, 0, 0)), place.turned(float3(0.3, 0.2, 0.7)), place.Scale(2));
            Game.tip = cmd.SpawnChild(Game.root, Part, Tip, place.Local(position: float3(1, 2, 3)));
        }
        void Frame() { Change(); place.Follow(); Look(); Counted(); }

        """;

    [Test]
    public void AChildGivenAnotherParentGoesToTheSamePlaceOnItOrStays()
    {
        float[] stays = Tip(Run(Look + Two + "void Change() { if (Probe.frame == 2) { cmd.AddChild(Game.other, Game.tip); cmd.Add(Game.tip, place.localOf(Game.tip, Game.other)); } }", 5));
        Assert.That(stays, Is.EqualTo(new float[] { 11, 2, 3, 1 }).Within(0.001f));
        float[] jumps = Tip(Run(Look + Two.Replace(", place.turned(float3(0.3, 0.2, 0.7))", "") + "void Change() { if (Probe.frame == 2) cmd.AddChild(Game.other, Game.tip); }", 5));
        Assert.That(jumps, Is.EqualTo(new float[] { 102, 4, 6, 2 }));
    }

    [Test]
    public void AChildLetGoStaysAndOneWhoseParentIsDeletedGoes()
    {
        uint[] letGo = Run(Look + Two + "void Change() { if (Probe.frame == 2) cmd.RemoveChild(Game.root, Game.tip); if (Probe.frame == 3) cmd.Delete(Game.root); }", 6);
        Assert.That((Tip(letGo)[0], letGo[5]), Is.EqualTo((11f, 1u)));
        Assert.That(Run(Look + Two + "void Change() { if (Probe.frame == 2) cmd.Delete(Game.root); }", 5)[5], Is.Zero);
        Assert.That(Run(Look + Chain + """
            void Frame() { Change(); place.Follow(); Look(); Counted(); }
            void Change() { if (Probe.frame == 2) cmd.Delete(Game.root); }
            """, 5)[5], Is.Zero, "a whole chain at once");
    }

    [Test]
    public void ALocalWithoutAParentStaysAndCarriesItsOwnChildren()
    {
        uint[] probe = Run(Look + """
            void Start() { Entity top = cmd.Spawn(Part, place.Position(float3(3, 4, 5))); cmd.SpawnChild(top, Part, Tip, place.Local(position: float3(1, 0, 0))); }
            void Frame() { place.Follow(); Look(); Counted(); }
            """, 4);
        Assert.That((Tip(probe)[0], Tip(probe)[1], probe[5]), Is.EqualTo((4f, 4f, 2u)));
    }

    [Test]
    public void AThingIsDrawnBetweenItsLastTwoSteps()
    {
        // 100 steps a second and 240 frames: whatever part of a step has passed, it is drawn that much further.
        uint[] probe = Run("""
            void Start() { cmd.Spawn(Root, place.Smooth); }
            [Rate(100)] void FixedStep() { Move(); }
            void Move(ref place.Position p) { p.position.x += 1; }
            void Frame() { See(); Counted(); }
            void See(Entity e, in place.Position p)
            {
                // The first step is at time 0, and what is shown is one step behind.
                float now = float(Probe.frame + 1) * 100.0 / 240.0;
                if (Probe.frame > 3 && abs(place.shown(e.id).position.x - now) > 0.01) Probe.wrong++;
            }
            """, 40);
        Assert.That(probe[6], Is.Zero);
    }
}
