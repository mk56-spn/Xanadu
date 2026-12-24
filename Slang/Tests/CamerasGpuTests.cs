using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary><c>engine.camera</c> (Docs/xslang/frame-lists.md §7.6): what is seen while things move, at any frame rate.</summary>
public sealed class CamerasGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>Seconds, and what was seen at the end of them: the middle, the zoom, the shake, and four numbers of the test's own.</summary>
    private readonly record struct Seen(double At, float X, float Y, float Z, float Zoom, float Shake, float A, float B, float C, float D);

    private const string Game = """
        module game;
        using engine.camera as camera;
        using engine.place as place;
        using engine.view as view;
        singleton Probe { float x; float y; float z; float zoom; float shake; float a; float b; float c; float d; }
        tag Runner;
        prefab Player { place.Position; Runner; }
        void Look() {
            Probe.x = camera.Main.position.x; Probe.y = camera.Main.position.y; Probe.z = camera.Main.position.z;
            Probe.zoom = camera.Main.zoom; Probe.shake = length(camera.Shake.now);
        }

        """;

    /// <summary>What <paramref name="seconds"/> of a game show at <paramref name="rate"/> frames a second.</summary>
    private static List<Seen> Play(string game, int rate, double seconds)
    {
        var seen = new List<Seen>();
        List<(string, string)> files = SpineModules.ResolveImports([("game.xs", Game + game)], Path.Combine(ShippedLibrary.Path, "..", "Spine"));
        FrameProbe.Play(SpineBackend.CompileFrames(files), world =>
        {
            for (int i = 1; i <= (int)Math.Round(seconds * rate); i++)
            {
                float[] p = [.. world.Run([i / (double)rate], 1.0 / rate).Select(BitConverter.UInt32BitsToSingle)];
                seen.Add(new Seen(i / (double)rate, p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7], p[8]));
            }
        });
        return seen;
    }

    private const string Chased = """
        void Start() { Make(); }
        void Make() {
            Entity p = cmd.Spawn(Player, place.Smooth);
            cmd.Spawn(camera.FlatCamera, camera.Follow(target: p, dead: float3(20, 10, 0), time: 0.4, ahead: 0.25));
        }
        void FixedStep() { Go(); }
        void Go(ref place.Position p, Runner) { float t = GameClock.time; p.position = float3(300 * t + 80 * sin(t * 3), 120 * sin(t * 2), 0); }
        void Frame() { camera.Run(); Look(); }
        """;

    [Test]
    public void ACameraTakesTheSameWayAtThirtyAndAtTwoHundredAndFortyFramesASecond()
    {
        List<Seen> slow = Play(Chased, 30, 3), fast = Play(Chased, 240, 3);
        // The first frame is where a camera starts, and that is later at 30 a second: it wears off.
        foreach (Seen s in slow.Skip(29))
        {
            Seen f = fast.Find(o => Math.Abs(o.At - s.At) < 1e-6);
            Assert.That(f.X, Is.EqualTo(s.X).Within(0.5f), $"at {s.At:0.00} s, of a way of 900");
            Assert.That(f.Y, Is.EqualTo(s.Y).Within(0.5f), $"at {s.At:0.00} s");
        }
        Assert.That(slow[^1].X, Is.GreaterThan(800f), "it did follow");
    }

    [Test]
    public void ItStaysStillWhileItsTargetIsInTheDeadZoneAndGoesAheadOfOneThatRuns()
    {
        string Game(string way, float ahead) => $$"""
            void Start() { Make(); }
            void Make() { Entity p = cmd.Spawn(Player); cmd.Spawn(camera.FlatCamera, camera.Follow(target: p, dead: float3(50, 50, 0), time: 0.2, ahead: {{FormattableString.Invariant($"{ahead:0.0}")}})); }
            void Frame() { Go(); camera.Run(); Look(); }
            void Go(ref place.Position p, Runner) { p.position = {{way}}; }
            """;
        List<Seen> still = Play(Game("float3(45 * sin(time * 5), 0, 0)", 0), 60, 1);
        Assert.That(still.Select(s => s.X), Is.All.EqualTo(still[0].X));
        // Out of the zone the target drags the camera behind it, 50 back, and half a second ahead of 200 a second is 100 on.
        Assert.That(Play(Game("float3(200 * time, 0, 0)", 0), 60, 3)[^1].X, Is.InRange(530f, 550f));
        Assert.That(Play(Game("float3(200 * time, 0, 0)", 0.5f), 60, 3)[^1].X, Is.InRange(630f, 650f));
    }

    [Test]
    public void EveryFramedThingIsInThePictureAndTheCameraStaysInItsBox()
    {
        const string game = """
            component Way { float2 speed; }
            prefab Thing { place.Position; camera.Framed(30); Way; }
            void Start() { Make(); }
            void Make() {
                cmd.Spawn(Thing, Way(float2(-300, 0)));
                cmd.Spawn(Thing, Way(float2(500, 100)));
                cmd.Spawn(camera.FlatCamera, camera.Frames(margin: 1.1, furthest: 0.05, closest: 2, time: 0.1));
            }
            void Frame() { Go(); camera.Run(); Look(); Empty(); Ask(); }
            void Go(ref place.Position p, in Way w) { p.position = float3(w.speed * min(time, 2), 0); }
            void Empty() { Probe.a = 0; }
            void Ask(in place.Position p, in Way w) { float across = (p.position.x - camera.Main.position.x) * camera.Main.zoom / 1920 + 0.5; if (w.speed.x < 0) Probe.b = across; else Probe.c = across; }
            """;
        List<Seen> seen = Play(game, 60, 3);
        Assert.That(seen[^1].Zoom, Is.EqualTo(960 / ((1600 + 60) / 2f * 1.1f)).Within(0.01f), "as near as they allow");
        Assert.That(seen.Skip(30).Select(s => s.B), Is.All.InRange(0f, 0.5f));
        Assert.That(seen.Skip(30).Select(s => s.C), Is.All.InRange(0.5f, 1f));

        const string boxed = """
            void Start() { Make(); }
            void Make() { Entity p = cmd.Spawn(Player); cmd.Spawn(camera.FlatCamera, camera.Follow(target: p, time: 0), camera.Within(float3(-1000, -100, 0), float3(3000, 100, 0))); }
            void Frame() { Go(); camera.Run(); Look(); }
            void Go(ref place.Position p, Runner) { p.position = float3(-2000 + 4000 * time, 400, 0); }
            """;
        List<Seen> walls = Play(boxed, 30, 2);
        Assert.That(walls.Min(s => s.X), Is.EqualTo(-40f).Within(1e-3), "half a picture of 1920 from the left side");
        Assert.That(walls.Max(s => s.X), Is.EqualTo(2040f).Within(1e-3));
        Assert.That(walls.Select(s => s.Y), Is.All.Zero, "a box lower than the picture is in its middle");
    }

    [Test]
    public void AnotherCameraInChargeIsGoneToWithoutAJumpAlsoOnTheWayToTheLast()
    {
        const string game = """
            tag Second;
            void Start() { Make(); }
            void Make() {
                cmd.Spawn(camera.FlatCamera, camera.Camera(1, 0.5));
                cmd.Spawn(camera.FlatCamera, Second, camera.Camera(0, 0.5), camera.Flat(4), place.Position(float3(800, 0, 0)));
            }
            void Frame() { Choose(); camera.Run(); Look(); }
            void Choose(ref camera.Camera c, Second) { c.priority = (time > 0.5 && time < 0.75) || time > 1.5 ? 2 : 0; }
            """;
        List<Seen> seen = Play(game, 120, 2.5);
        Assert.That(seen.Zip(seen.Skip(1), (a, b) => Math.Abs(b.X - a.X)).Max(), Is.LessThan(25f), "the whole way is 800 in 60 frames");
        Assert.That(seen.Max(s => s.At < 1.4 ? s.X : 0), Is.InRange(300f, 500f), "it turned back half way");
        Assert.That(seen.Find(s => s.At > 1.45).X, Is.Zero.Within(1e-2));
        Assert.That(seen[^1].X, Is.EqualTo(800f).Within(1e-2));
        Assert.That(seen[^1].Zoom, Is.EqualTo(4f).Within(1e-3));
    }

    [Test]
    public void ShakesAddUpAndDieAway()
    {
        string Game(string many) => $$"""
            void Start() { Make(); }
            void Make() { cmd.Spawn(camera.FlatCamera); }
            void Frame() { if (time > 0.1 && Probe.d == 0) Hit(); camera.Run(); Look(); }
            void Hit() { Probe.d = 1; {{many}} }
            """;
        List<Seen> one = Play(Game("camera.shake(0.4);"), 120, 1.5), two = Play(Game("camera.shake(0.4); camera.shake(0.4);"), 120, 1.5);
        Assert.That(one.Max(s => s.Shake), Is.GreaterThan(1f));
        Assert.That(two.Max(s => s.Shake), Is.GreaterThan(2 * one.Max(s => s.Shake)));
        Assert.That(two[^1].Shake, Is.Zero);
        Assert.That(two.Zip(two.Skip(20), (a, b) => Math.Abs(b.X - a.X)).Max(), Is.Zero, "the camera itself stands still");
    }

    [Test]
    public void APathGoesThroughItsPointsAndPixelsGoBackToTheWorld()
    {
        const string game = """
            void Start() { Make(); }
            void Make() {
                camera.Path way;
                for (uint i = 0; i < 32; i++) way.points[i] = float4(0, 0, 0, 0);
                way.points[1] = float4(100, 50, 0, 0); way.points[2] = float4(300, -20, 0, 0); way.count = 3; way.closed = false;
                Entity line = cmd.Spawn(way);
                cmd.Spawn(camera.FlatCamera, camera.Flat(2.5), camera.OnPath(line, 0));
            }
            void Frame() { Go(); camera.Run(); Look(); Ask(); }
            void Go(ref camera.OnPath p) { p.at = time; }
            void Ask() {
                float2 there = camera.toWorld(camera.toScreen(float2(123, -45)));
                Probe.a = there.x; Probe.b = there.y;
                view.View v;
                Probe.c = view.mainView(v) && view.canSee(v, float3(camera.middle(), 0) + float3(960 / 2.5 + 9, 0, 0), 10) ? 1 : 0;
                Probe.d = view.canSee(v, float3(camera.middle(), 0) + float3(960 / 2.5 + 11, 0, 0), 10) ? 1 : 0;
            }
            """;
        List<Seen> seen = Play(game.Replace("camera.Run();", "camera.Run(); view.FindViews();"), 4, 3);
        Assert.That(seen.Select(s => s.X).Where((_, i) => i % 4 == 3), Is.EqualTo(new[] { 100f, 300f, 300f }).Within(1e-3), "at whole seconds, and then its end");
        Assert.That(seen[3].Y, Is.EqualTo(50f).Within(1e-3));
        Assert.That(seen.Select(s => s.A), Is.All.EqualTo(123f).Within(0.05f));
        Assert.That(seen.Select(s => s.B), Is.All.EqualTo(-45f).Within(0.05f));
        Assert.That(seen.Select(s => s.C), Is.All.EqualTo(1f), "a ball that reaches into the picture is seen");
        Assert.That(seen.Select(s => s.D), Is.All.Zero, "one just out of it isn't");
    }

    [Test]
    public void AnEyeFollowsAndLooksAtItsTargetAndGoesBackToFrameAGroup()
    {
        const string follow = """
            void Start() { Make(); }
            void Make() {
                Entity p = cmd.Spawn(Player, place.Rotation);
                cmd.Spawn(camera.EyeCamera, camera.Follow(target: p, offset: float3(0, -2, -6), time: 0.2), camera.LooksAt(p, 0.2));
            }
            void Frame() { Go(); camera.Run(); Look(); Ask(); }
            void Go(ref place.Position p, ref place.Rotation r, Runner) { p.position = float3(10 * min(time, 1), 0, 20); r = place.turned(float3(0, 1.57079633 * min(time, 1), 0)); }
            void Ask(in place.Position p, Runner) {
                float3 away = p.position - camera.Main.position;
                Probe.a = length(away);
                Probe.b = dot(place.turn(camera.Main.rotation, float3(0, 0, 1)), away / length(away));
            }
            """;
        Seen end = Play(follow, 60, 3)[^1];
        Assert.That(end.A, Is.EqualTo(MathF.Sqrt(40)).Within(0.05f), "as far off as its offset is long");
        Assert.That(end.B, Is.GreaterThan(0.9999f), "with it in the middle");
        Assert.That((end.X, end.Z), Is.EqualTo((4f, 20f)).Using<(float X, float Z)>((a, b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Z - b.Z) < 0.05f), "and still behind it, once it turned a quarter");

        const string group = """
            component Way { float x; }
            prefab Thing { place.Position; camera.Framed(1); Way; }
            void Start() { Make(); }
            void Make() { cmd.Spawn(Thing, Way(-1)); cmd.Spawn(Thing, Way(1)); cmd.Spawn(camera.EyeCamera, camera.Frames(margin: 1.1, furthest: 200, closest: 2, time: 0.1)); }
            void Frame() { Go(); camera.Run(); Look(); view.FindViews(); Clear(); Ask(); }
            void Go(ref place.Position p, in Way w) { p.position = float3(w.x * (4 + 10 * min(time, 1)), 0, 0); }
            void Clear() { Probe.c = 0; }
            void Ask(in place.Position p, in Way w) { view.View v; bool seen = view.mainView(v) && view.canSee(v, p.position, 0); if (w.x < 0) Probe.a = seen ? 1 : 0; else Probe.b = seen ? 1 : 0; }
            """;
        List<Seen> seen = Play(group, 60, 2);
        Assert.That(seen.Skip(20).Select(s => s.A + s.B), Is.All.EqualTo(2f), "both of them, also while they part");
        Assert.That(-seen[^1].Z, Is.GreaterThan(-seen[5].Z + 5), "from further back");
    }
}
