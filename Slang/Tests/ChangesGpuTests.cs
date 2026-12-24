using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Systems that run over what was written since they last ran, and things switched off (Docs/xslang/frame-lists.md §7.9), on the GPU.</summary>
public sealed class ChangesGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const uint All = 0xFF;

    private const string World = """
        module game;
        component Value { uint v; float4 more; }
        component Other { float4x4 m; uint v; }
        component Id { uint n; }
        [CanSwitch] component Lamp { uint n; }
        [CanSwitch] tag Marked;
        tag Extra;
        singleton Probe { uint seen; uint also; uint frame; uint runs; }
        void Start() { Make(); }
        [Threads(8)] void Make(uint i) { cmd.Spawn(Id(i), Value(0), Other(), Lamp(i), Marked); }
        void Clear() { Probe.seen = 0; Probe.also = 0; }
        void Next() { Probe.frame++; }

        """;

    private const string See = "void See([Changed] in Value x, in Id i) { InterlockedOr(Probe.seen, 1u << i.n); }\n";

    /// <summary><c>Probe.seen</c> and <c>Probe.also</c> after each frame of <paramref name="list"/>.</summary>
    private static List<(uint Seen, uint Also)> Play(string code, string list, int frames)
    {
        var seen = new List<(uint, uint)>();
        FrameProbe.Play(SpineBackend.CompileFrames([("game.xs", World + (list.Contains("See()") ? See : "") + code + $"\nvoid Frame() {{ Clear(); {list} Next(); }}\n")]), world =>
        {
            for (int f = 0; f < frames; f++)
            {
                uint[] words = world.Run();
                seen.Add((words[0], words[1]));
            }
        });
        return seen;
    }

    private static uint[] Seen(string code, string list, int frames) => [.. Play(code, list, frames).Select(s => s.Seen)];

    [Test]
    public void ANewValueIsSeenOnceAndAnEqualOneNever()
    {
        const string Drive = "void Drive(ref Value x, in Id i) { if (i.n == Probe.frame) x.v = 5; else x.v = x.v; }";
        Assert.That(Seen(Drive, "Drive(); See();", 10), Is.EqualTo(new uint[] { All, 2, 4, 8, 16, 32, 64, 128, 0, 0 }));
    }

    [TestCase("at<Value>(e)->v = 5;")]
    [TestCase("at<Value>(e)->v++;")]
    [TestCase("++at<Value>(e)->v;")]
    [TestCase("at<Value>(e)->more.xy = float2(1, 2);")]
    [TestCase("Value* x = at<Value>(e); x->v = 5;")]
    [TestCase("(*at<Value>(e)).v = 5;")]
    [TestCase("*at<Value>(e) = Value(5);")]
    [TestCase("raise(at<Value>(e)->v);")]
    [TestCase("InterlockedAdd(at<Value>(e)->v, 1u);")]
    [TestCase("cmd.Add(e, Value(5));")]
    public void AWriteThroughAnEntityIsSeen(string write) =>
        Assert.That(Seen($"void raise(inout uint v) {{ v++; }}\nvoid Drive(Entity e, in Id i) {{ if (i.n == 3 && Probe.frame == 2) {{ {write} }} }}", "Drive(); See();", 5), Is.EqualTo(new uint[] { All, 0, 8, 0, 0 }));

    [TestCase("uint v = at<Value>(e)->v; if (v == 9) Probe.runs = v;")]
    [TestCase("Value x = *at<Value>(e); if (x.v == 9) Probe.runs = 1;")]
    [TestCase("if (twice(at<Value>(e)->v) == 9 || at<Value>(e)->more.x == 4) Probe.runs = 1;")]
    [TestCase("Value x = get<Value>(e); if (x.v == 9) Probe.runs = 1;")]
    public void AReadIsNoChange(string read) =>
        Assert.That(Seen($"uint twice(uint v) {{ return v * 2; }}\nvoid Drive(Entity e, in Id i) {{ {read} }}", "Drive(); See();", 3), Is.EqualTo(new uint[] { All, 0, 0 }));

    [Test]
    public void WhatIsWrittenWhileASystemDoesNotRunWaitsForIt()
    {
        const string Drive = "void Drive(ref Value x, in Id i) { if (i.n == Probe.frame) x.v = 5; }";
        Assert.That(Seen(Drive, "Drive(); if (Probe.frame % 3 == 2) See();", 9), Is.EqualTo(new uint[] { 0, 0, All, 0, 0, 0b111000, 0, 0, 0b11000000 }));
    }

    [Test]
    public void AWriteAfterItInTheListIsSeenTheNextFrame()
    {
        const string Drive = "void Drive(ref Value x, in Id i) { if (i.n == Probe.frame) x.v = 5; }";
        Assert.That(Seen(Drive, "See(); Drive();", 5), Is.EqualTo(new uint[] { All, 1, 2, 4, 8 }));
    }

    [Test]
    public void ItsOwnWritesAreNewsToOthersOnly()
    {
        const string Code = """
            void Grow([Changed] ref Value x, in Id i) { InterlockedOr(Probe.seen, 1u << i.n); if (x.v < 3) x.v++; }
            void Also([Changed] in Value x, in Id i) { InterlockedOr(Probe.also, 1u << i.n); }
            void Drive(ref Value x, in Id i) { if (i.n == 4 && Probe.frame == 2) x.v = 0; }
            """;
        Assert.That(Play(Code, "Drive(); Also(); Grow();", 5), Is.EqualTo(new (uint, uint)[] { (All, All), (0, All), (16, 16), (0, 16), (0, 0) }));
    }

    [Test]
    public void EitherOfTwoWatchedComponentsIsEnough()
    {
        const string Code = """
            void Both([Changed] in Value x, [Changed] in Other o, in Id i) { InterlockedOr(Probe.also, 1u << i.n); }
            void Drive(ref Value x, ref Other o, in Id i) { if (Probe.frame == 1 && i.n == 1) x.v = 5; if (Probe.frame == 2 && i.n == 2) o.v = 5; if (Probe.frame == 3 && i.n == 3) o.m[2][1] = 5; }
            """;
        Assert.That(Play(Code, "Drive(); Both();", 5).Select(s => s.Also), Is.EqualTo(new uint[] { All, 2, 4, 8, 0 }));
    }

    [Test]
    public void ARowThatMovesIsNoNewsAndKeepsItsNews()
    {
        // In frame 1, 0 leaves (the last row fills its place), 1 and 2 change archetype, and 6 is written.
        const string Drive = """
            void Drive(Entity e, in Id i) {
                if (Probe.frame != 1) return;
                if (i.n == 0) cmd.Delete(e);
                if (i.n == 1 || i.n == 2) cmd.Add(e, Extra);
                if (i.n == 6 || i.n == 2) at<Value>(e)->v = 5;
            }
            """;
        Assert.That(Seen(Drive, "Drive(); See();", 4), Is.EqualTo(new uint[] { All, 0b1000100, 0, 0 }));
    }

    [Test]
    public void NotesGrowWithTheirArchetype()
    {
        const string Code = """
            component Many { uint n; uint v; }
            [Threads(300)] void More(uint i) { cmd.Spawn(Many(Probe.frame * 300 + i, 0)); }
            void Drive(ref Many m) { if (m.n == 7 && Probe.frame == 5) m.v = 1; }
            void Count([Changed] in Many m) { Probe.seen++; }
            """;
        Assert.That(Seen(Code, "if (Probe.frame < 4) More(); Drive(); Count();", 7), Is.EqualTo(new uint[] { 300, 300, 300, 300, 0, 1, 0 }));
    }

    private const string Off = """
        void Lit(in Lamp l) { InterlockedOr(Probe.seen, 1u << l.n); }
        void Dark(in Id i, !Lamp) { InterlockedOr(Probe.also, 1u << i.n); }

        """;

    [Test]
    public void ASwitchedOffComponentIsAsIfItWereNotThere()
    {
        const string Drive = """
            void Drive(Entity e, in Id i) {
                if (Probe.frame == 1 && i.n < 3) switchOff<Lamp>(e);
                if (Probe.frame == 2 && i.n == 1) switchOn<Lamp>(e);
                if (Probe.frame == 3 && i.n == 4) cmd.Add(e, Extra);
                if (Probe.frame == 3 && i.n == 0) cmd.Add(e, Extra);
                if (Probe.frame == 4 && isOff<Lamp>(e) != (i.n == 0 || i.n == 2)) Probe.runs = 1;
            }
            """;
        Assert.That(Play(Off + Drive, "Drive(); Lit(); Dark();", 5), Is.EqualTo(new (uint, uint)[] { (All, 0), (0xF8, 7), (0xFA, 5), (0xFA, 5), (0xFA, 5) }));
    }

    [Test]
    public void ATagSwitchesToo()
    {
        const string Code = """
            void With(in Id i, Marked) { InterlockedOr(Probe.seen, 1u << i.n); }
            void Without(in Id i, !Marked) { InterlockedOr(Probe.also, 1u << i.n); }
            void Drive(Entity e, in Id i) { if (Probe.frame == 1 && i.n % 2 == 0) switchOff<Marked>(e); if (Probe.frame == 2) switchOn<Marked>(e); }
            """;
        Assert.That(Play(Code, "Drive(); With(); Without();", 3), Is.EqualTo(new (uint, uint)[] { (All, 0), (0xAA, 0x55), (All, 0) }));
    }

    [Test]
    public void AnEntityThatIsOffIsSeenByNoSystemButCanBeReached()
    {
        const string Code = """
            singleton Kept { Entity e; }
            void Keep(Entity e, in Id i) { if (i.n == 5) Kept.e = e; }
            void Any(in Id i) { InterlockedOr(Probe.also, 1u << i.n); }
            void Drive() {
                if (Probe.frame == 1) switchOff(Kept.e);
                if (Probe.frame == 2 && isOff(Kept.e)) at<Value>(Kept.e)->v = 7;
                if (Probe.frame == 3) switchOn(Kept.e);
            }
            """;
        Assert.That(Play(Code, "if (Probe.frame == 0) Keep(); Drive(); Any(); See();", 5), Is.EqualTo(new (uint, uint)[] { (All, All), (0, 0xDF), (0, 0xDF), (32, All), (0, All) }));
    }

    [Test]
    public void SwitchedOnCountsAsWritten()
    {
        const string Code = """
            void Watch([Changed] in Lamp l) { InterlockedOr(Probe.seen, 1u << l.n); }
            void Drive(Entity e, in Id i) { if (i.n != 3) return; if (Probe.frame == 1) switchOff<Lamp>(e); if (Probe.frame == 2) at<Lamp>(e)->n = 6; if (Probe.frame == 4) switchOn<Lamp>(e); }
            """;
        Assert.That(Seen(Code, "Drive(); Watch();", 6), Is.EqualTo(new uint[] { All, 0, 0, 0, 64, 0 }));
    }

    [Test]
    public void ALookDrawsNothingThatIsOff() => FrameProbe.Play(SpineBackend.CompileFrames([("off.xs", """
        pool Surface strip[1] { format: r32f, size: (4, 1), life: one_frame };
        [CanSwitch] component Shine { float at; }
        component Number { uint n; }
        singleton Probe { uint frame; }
        void Start() { Make(); }
        [Threads(4)] void Make(uint i) { cmd.Spawn(Number(i), Shine(i + 1), Target(strip.slot(0u)), DrawRect(float4(i, 0, 1, 1)), DrawOrder(0)); }
        void Frame() { Turn(); Next(); }
        void Turn(Entity e, in Number n)
        {
            if (Probe.frame == 2 && n.n == 1) switchOff<Shine>(e);
            if (Probe.frame == 2 && n.n == 2) switchOff(e);
            if (Probe.frame == 4) switchOn<Shine>(e);
        }
        void Next() { Probe.frame++; }
        colour ShineLook(in Shine s, Pixel px) { return float4(s.at, 0, 0, 1); }
        """)]), world =>
    {
        world.Run(2);
        float[] Strip()
        {
            world.World.Bridge.RequestSurface("strip", 0);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        }

        Assert.That(Strip(), Is.EqualTo(new[] { 1f, 0f, 0f, 4f }));
        Assert.That(Strip(), Is.EqualTo(new[] { 1f, 0f, 0f, 4f }));
        Assert.That(Strip(), Is.EqualTo(new[] { 1f, 2f, 0f, 4f }));
    });

    [TestCase("void See([Changed] out Value x) { x = Value(1); }", "[Changed] is on a component the system reads")]
    [TestCase("bool See([Changed] in Value x) { return true; }", "gives nothing back")]
    [TestCase("void See([Changed] Extra) { }", "[Changed] is on a component the system reads")]
    [TestCase("void See(Entity e, in Id i) { switchOff<Value>(e); }", "Value can't be switched off")]
    public void WhatCannotBeIsSaid(string code, string problem) =>
        Assert.That(() => SpineBackend.CompileFrames([("game.xs", World + code + "\nvoid Frame() { Clear(); See(); Next(); }\n")]), Throws.InstanceOf<XSlang.XsError>().With.Message.Contains(problem));
}
