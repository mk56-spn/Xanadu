using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Names two modules both declare (Docs/xslang/frame-lists.md §5.1): each module's own, written apart for the back end.</summary>
public sealed class FrameNameTests
{
    private const string Library = """
        module lib.pad;
        const uint Most = 3u, Least = 1u;
        struct Pair { uint a; uint b; };
        public event Press { uint code; }
        public component Place { float at; }
        tag Hot;
        uint total(uint n) { return min(n + Least, Most); }
        public singleton Pad { uint total; uint Least; Pair last; }
        public void Advance() { Tap(); Hear(); }
        void Tap() { cmd.Emit(Press(total(Pad.total))); }
        void Hear(Press Hot) { uint total = Hot.code; Pad.total += total; }
        """;

    private static CompileResult Compiled(params string[] files) =>
        FrameCompiler.CompileFrontEnd(files.Select((text, k) => ($"m{k}.xs", text)), []);

    private static SpineIr Ir(params string[] files)
    {
        CompileResult result = Compiled(files);
        Assert.That(result.Problems.Select(p => p.Message), Is.Empty);
        return result.Ir!;
    }

    private static string World(string rest) => $$"""
        module game;
        using lib.pad as pad;
        {{rest}}
        """;

    [Test]
    public void EachModulesNameIsItsOwn()
    {
        SpineIr ir = Ir(World("""
            event Press { float force; }
            tag Hot;
            uint total(uint Most) { return Most; }
            singleton Game { uint total; }
            void Frame() { pad.Advance(); Send(); Read(); ReadTheirs(); }
            void Send() { cmd.Emit(Press(float(total(Game.total)))); }
            void Read(Press p) { Game.total += uint(p.force); }
            void ReadTheirs(pad.Press p) { Game.total += p.code; }
            """), Library);

        Assert.That(ir.Events.Select(e => e.Name), Is.EquivalentTo(new[] { "_xsp_game__Press", "_xsp_lib_dpad__Press" }));
        Assert.That(ir.Tags.Select(t => t.Name), Is.SupersetOf(new[] { "_xsp_game__Hot", "_xsp_lib_dpad__Hot" }));
        Assert.That(ir.Names["_xsp_lib_dpad__Press"], Is.EqualTo(new PackageNameRef("Press", "lib.pad", "lib.pad", "EventItem")));
        Assert.That(ir.Components.Select(c => c.Name), Does.Contain("Place"), "a name one module has stays as written");

        string Body(string system) => ir.Doll1Systems.Single(s => s.Name.StartsWith(system + "__")).BodyText;
        Assert.That(Body("Send"), Does.Contain("emit").And.Contain("_xsp_game__total(_spineSingle_Game[0].total)"));
        Assert.That(Body("Tap"), Does.Contain("_xsp_lib_dpad__total(_spineSingle_Pad[0].total)"));
        Assert.That(Body("Hear"), Does.Contain("uint total = Hot.code").And.Not.Contain("_xsp_"), "its parameter and variable are its own");
        Assert.That(ir.Helpers.Single(h => h.Name == "_xsp_game__total").Text, Is.EqualTo("uint _xsp_game__total(uint Most) { return Most; }"));
    }

    [Test]
    public void AConstantsEveryNameIsApart()
    {
        SpineIr ir = Ir(World("const uint Few = 2u, Least = 9u; singleton Game { uint n; } void Frame() { pad.Advance(); A(); } void A() { Game.n = Least + Few; }"), Library);
        Assert.That(ir.Doll1Systems.Single(s => s.Name.StartsWith("A__")).BodyText, Does.Contain("_xsp_game__Least + Few"));
        Assert.That(ir.Helpers.Select(h => h.Text), Has.Some.Contains("Most = 3u, _xsp_lib_dpad__Least = 1u"));
        Assert.That(ir.Helpers.Select(h => h.Text), Has.Some.Contains("uint Least;"), "a field is its struct's");
    }

    [Test]
    public void AStringWrittenApartTakesItsLengthWithIt()
    {
        SpineIr ir = Ir(World("string Pad = \"abcde\"; singleton Game { uint n; } void Frame() { pad.Advance(); A(); } void A() { Game.n = PadLength + Pad[0]; }"), Library);
        Assert.That(ir.Doll1Systems.Single(s => s.Name.StartsWith("A__")).BodyText, Does.Contain("_xsp_game__PadLength + _xsp_game__Pad[0]"));
        Assert.That(ir.Helpers.Select(h => h.Text), Has.Some.Contains("_xsp_game__PadLength = 5u"));
    }

    [Test]
    public void NamesNothingSharesStayAsWritten() =>
        Assert.That(Ir(World("singleton Game { uint n; } void Frame() { pad.Advance(); A(); } void A() { Game.n++; }"), Library).Names, Is.Empty);

    [Test]
    public void WhatTheHostFindsByNameIsDeclaredOnce() => Assert.That(
        Compiled("module a; using b as b; inbox uint sizes[4]; void Frame() { b.Go(); }", "module b; inbox uint sizes[4]; singleton B { uint n; } public void Go() { Add(); } void Add() { B.n++; }")
            .Problems.Select(p => p.Problem),
        Has.Some.Contains("sizes is declared in b too, and the host finds it by its name"));

    [Test]
    public void ABareNameTwoModulesShareIsRefused()
    {
        const string use = "singleton Game { uint n; } void Frame() { A(); } void A() { Game.n = pick(1u); }";
        const string one = "public uint pick(uint n) { return n; }", two = "public uint pick(uint n) { return n + 1u; }";
        Assert.That(Compiled($"module a; using b; using c; {use}", $"module b; {one}", $"module c; {two}").Problems.Select(p => p.Problem),
            Has.Some.Contains("pick is public in b and c: use one 'as' an alias"));
        Assert.That(Compiled($"module a; using b; using c as c; {use.Replace("pick", "c.pick")}", $"module b; {one}", $"module c; {two}").Problems.Select(p => p.Message), Is.Empty);
    }

    [Test]
    public void AnAliasMayShareANameWithVariablesParametersAndFields()
    {
        const string fieldLib = """
            module ui.field;
            public component FieldSettings { uint maxLength; }
            public prefab TextField { FieldSettings(64u); }
            public singleton FieldState { uint caret; }
            public const uint CutCommand = 1u;
            public const uint Hit = 7u;
            """;
        const string app = """
            module app;
            using ui.field as field;
            public event Changed { Entity field; }
            struct Box { uint Hit; };
            singleton Game { uint n; }
            void Frame() { Edit(); UseEntity(); UsePrefab(); UseStruct(); }
            void Edit(ref field.FieldSettings field) { if (has<field.FieldSettings>(field)) return; Game.n = field.maxLength + field.FieldState.caret; }
            void UseEntity() { Entity field = ENTITY_NONE; if (field.id == 0u) Game.n = field.CutCommand; }
            void UsePrefab(field.TextField field) { Game.n = field.maxLength; }
            void UseStruct() { Box field; field.Hit = 3u; Game.n = field.Hit; }
            """;
        CompileResult result = Compiled(fieldLib, app);
        Assert.That(result.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(result.Ir!.Doll1Systems.Single(s => s.Name.StartsWith("UsePrefab__")).BodyText, Does.Contain("_field__xsp_ui_dfield__FieldSettings.maxLength"));
        Assert.That(result.Ir!.Doll1Systems.Single(s => s.Name.StartsWith("UseStruct__")).BodyText, Does.Contain("field.Hit = 3u"));
    }
}
