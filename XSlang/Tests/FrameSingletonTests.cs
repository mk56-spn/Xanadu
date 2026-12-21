using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Singletons built as a prefab, and an entity's events (Docs/xslang/frame-lists.md §5.1, §5.4).</summary>
public sealed class FrameSingletonTests
{
    private const string World = """
        component Health { int hp; }
        component Place { float2 at, size; uint order = 3u; uint seen[4]; float area() { return size.x * size.y; } uint last; }
        component Other { uint order; }
        tag Shown;
        event Press { Entity lane; float time; }
        singleton Game { uint n; }
        prefab Sprite { Place; }
        singleton Field : Sprite { Shown; }
        """;

    private static string[] Problems(string source) => [.. FrameProgramTests.Read(World + "\n" + source).Problems.Select(p => p.Problem)];

    private static void Refuses(string source, string words) =>
        Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    private static void Takes(string source) => Assert.That(Problems(source), Is.Empty);

    private static string Once(string body) => $"void Frame() {{ A(); }} void A() {{ {body} }}";

    private static string Many(string body) => $"void Frame() {{ A(); }} void A(Entity e, in Health h) {{ {body} }}";

    [Test]
    public void ASingletonBuiltAsAPrefabIsItsEntity()
    {
        Takes(Once("Field.order = 4u; Field.at = float2(1.0, 2.0); Field.last = Field.seen[2]; cmd.Add(Field, Health(1)); Entity e = Field;"));
        Takes("void Frame() { A(); } void A(Entity e, Field) { Game.n++; }");
        Takes("void Frame() { if (Field.order > 2u) A(); } void A(in Health h, !Field) { Game.n++; }");
        Refuses(Once("Field.time = 1.0;"), "no component of singleton Field has a field time");
        Refuses(Once("Field.area = 1.0;"), "no component of singleton Field has a field area");
        Refuses(Once("cmd.Delete(Field);"), "singleton Field is never deleted");
        Refuses(Once("Field = cmd.Spawn();"), "Field is the singleton's entity, made once");
        Refuses("singleton Both : Sprite { Other; } void Frame() { A(); } void A() { Both.order = 1u; }", "Place and Other of singleton Both both have a field order");
    }

    [Test]
    public void ManyThreadsWriteItsFieldsByAssignmentOrAtomics()
    {
        Takes(Many("Field.order = 1u; Field.at = float2(1.0, 2.0);"));
        Takes(Many("Field.order++; Field.seen[1] += 2u; Field.last = max(Field.last, 3u);"));
        Takes(Many("Game.n |= 4u; Game.n &= 7u; Game.n ^= 1u;"));
        Takes(Once("Field.Place.order = 4u; Place p = Field.Place;"));
        Takes(Many("Field.Place.order = 4u;"));
        Refuses(Many("Field.order = Field.order + 1u;"), "writes Field.order from many threads, so it doesn't also read it");
        Refuses(Many("Field.order *= 2u;"), "can't update Field.order that way");
        Refuses(Many("Field.order = 1u; Field.order++;"), "both by assignment and atomically");
        Refuses(Many("Game = Game {};"), "can't write Game whole");
        Refuses(Many("Field.at += float2(1.0, 1.0);"), "Field.at is a float2: only whole-number fields");
        Refuses("void Frame() { } float4 L(Entity e, in Health h, Pixel px) { Field.Place.order = 1u; return float4(0, 0, 0, 0); }", "a look only draws: it can't write Field.Place.order");
        Refuses("void Frame() { } void touch(inout Place p) { p.order = 1u; } float4 L(Entity e, in Health h, Pixel px) { touch(Field.Place); return float4(0, 0, 0, 0); }", "a look only draws: it can't write Field.Place");
    }

    [Test]
    public void AnyCodeReachesOneByItsNameAndNoneTakesIt()
    {
        Takes("void Frame() { A(); } void A() { add(2); Game old = Game; Game = Game {}; Game.n = old.n; } void add(uint n) { Game.n = Game.n * n; }");
        Takes(Once("uint Game = 3; if (Game > 2) Field.order = Game;"));
        Refuses("void Frame() { A(); } void A(Game g) { g.n++; }", "A: singleton Game is reached by its name: write 'Game.field'");
        Refuses("void Frame() { A(); } void A() { add(Game); } void add(inout Game g) { g.n++; }", "add: singleton Game is reached by its name");
        Refuses("void Frame(Game g) { A(); } void A() { Game.n++; }", "Frame takes nothing");
        Refuses(Once("Game.missing = 1;"), "singleton Game has no field missing");
        Refuses(Once("add(); } void add() { Field.missing = 1;"), "add: no component of singleton Field has a field missing");
    }

    [Test]
    public void ASingletonsEntityHasItsId()
    {
        Takes(Once("Entity e = Field; if (e.id == Field.id) Game.n++;"));
        Refuses(Once("Field.id = 3;"), "Field is the singleton's entity, made once");
    }

    [Test]
    public void WhatAHelperWritesItsCallersDo()
    {
        const string helpers = "void count(uint n) { Game.n += n; } void deep() { count(2); } void raise(inout uint n) { n++; } ", reset = "void reset() { Game.n = 0; } ", dbl = "void doubleIt() { Game.n = Game.n * 2; }";
        Takes(Many("deep(); uint own; raise(own);") + helpers);
        Takes(Many("reset();") + reset);
        Takes(Once("reset(); deep(); raise(Game.n);") + helpers + reset);
        Refuses(Many("doubleIt();") + helpers + dbl, "writes Game.n from many threads, so it doesn't also read it");
        Refuses(Many("deep(); if (Game.n > 3) deep();") + helpers, "A: it updates Game.n from many threads, so it doesn't otherwise read it");
        Refuses(Many("raise(Game.n);") + helpers, "A: it runs over many, so it can't update Game.n that way");
        Refuses("void Frame() { } float4 L(Entity e, in Health h, Pixel px) { deep(); return float4(0, 0, 0, 0); }" + helpers, "count: look L calls it and only draws: it can't write Game.n");
    }

    [Test]
    public void AFunctionThatOnlyCallsIsCodeToCode()
    {
        FrameProgram program = FrameProgramTests.Read(World + """

            void Frame() { A(); B(); C(); }
            void A() { if (Game.n == 0) Game.n++; both(); }
            void both() { one(); two(); }
            void one() { Game.n += 1; }
            void two() { Game.n += 2; }
            void B() { one(); }
            void C() { D(); E(); }
            void D() { Game.n++; }
            void E(ref Health h) { h.hp++; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        FunctionRole Role(string name) => program.Functions.Single(f => f.Name == name).Role;
        Assert.That((Role("both"), Role("one"), Role("B"), Role("C"), Role("D")),
            Is.EqualTo((FunctionRole.Helper, FunctionRole.Helper, FunctionRole.System, FunctionRole.List, FunctionRole.System)));
    }

    [Test]
    public void AnEntitysEventsAreCountedAndIndexed()
    {
        static string Over(string body) => $"void Frame() {{ Tap(); A(); }} void Tap(Entity e, in Health h) {{ cmd.Emit(Press(e, 1.0)); }} void A(Entity e, Health h, Press[] presses) {{ {body} }}";
        Takes(Over("for (uint i = 0u; i < presses.count; i++) if (presses[i].time > 0.5) Game.n++;"));
        Refuses(Over("if (presses.length > 1u) Game.n++;"), "presses is read as 'presses[i]' and 'presses.count'");
        Refuses("void Frame() { A(); Tap(); } void Tap(Entity e, in Health h) { cmd.Emit(Press(e, 1.0)); } void A(Entity e, Health h, Press[] presses) { Game.n++; }",
            "Press: Frame/A reads it before Frame/Tap sends it");
    }
}
