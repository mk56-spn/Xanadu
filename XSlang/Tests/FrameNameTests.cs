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
        void Tap(Pad p) { cmd.Emit(Press(total(p.total))); }
        void Hear(Press Hot, Pad p) { uint total = Hot.code; p.total += total; }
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
            void Send(Game g) { cmd.Emit(Press(float(total(g.total)))); }
            void Read(Press p, Game g) { g.total += uint(p.force); }
            void ReadTheirs(pad.Press p, Game g) { g.total += p.code; }
            """), Library);

        Assert.That(ir.Events.Select(e => e.Name), Is.EquivalentTo(new[] { "_xsp_game__Press", "_xsp_lib_dpad__Press" }));
        Assert.That(ir.Tags.Select(t => t.Name), Is.SupersetOf(new[] { "_xsp_game__Hot", "_xsp_lib_dpad__Hot" }));
        Assert.That(ir.Names["_xsp_lib_dpad__Press"], Is.EqualTo(new PackageNameRef("Press", "lib.pad", "lib.pad", "EventItem")));
        Assert.That(ir.Components.Select(c => c.Name), Does.Contain("Place"), "a name one module has stays as written");

        string Body(string system) => ir.Doll1Systems.Single(s => s.Name.StartsWith(system + "__")).BodyText;
        Assert.That(Body("Send"), Does.Contain("emit").And.Contain("_xsp_game__total(_spineSingle_Game.slot(0u)[0].total)"));
        Assert.That(Body("Tap"), Does.Contain("_xsp_lib_dpad__total(_spineSingle_Pad.slot(0u)[0].total)"));
        Assert.That(Body("Hear"), Does.Contain("uint total = Hot.code").And.Not.Contain("_xsp_"), "its parameter and variable are its own");
        Assert.That(ir.Helpers.Single(h => h.Name == "_xsp_game__total").Text, Is.EqualTo("uint _xsp_game__total(uint Most) { return Most; }"));
    }

    [Test]
    public void AConstantsEveryNameIsApart()
    {
        SpineIr ir = Ir(World("const uint Few = 2u, Least = 9u; singleton Game { uint n; } void Frame() { pad.Advance(); A(); } void A(Game g) { g.n = Least + Few; }"), Library);
        Assert.That(ir.Doll1Systems.Single(s => s.Name.StartsWith("A__")).BodyText, Does.Contain("_xsp_game__Least + Few"));
        Assert.That(ir.Helpers.Select(h => h.Text), Has.Some.Contains("Most = 3u, _xsp_lib_dpad__Least = 1u"));
        Assert.That(ir.Helpers.Select(h => h.Text), Has.Some.Contains("uint Least;"), "a field is its struct's");
    }

    [Test]
    public void NamesNothingSharesStayAsWritten() =>
        Assert.That(Ir(World("singleton Game { uint n; } void Frame() { pad.Advance(); A(); } void A(Game g) { g.n++; }"), Library).Names, Is.Empty);

    [Test]
    public void WhatTheHostFindsByNameIsDeclaredOnce() => Assert.That(
        Compiled("module a; using b as b; inbox uint sizes[4]; void Frame() { b.Go(); }", "module b; inbox uint sizes[4]; singleton B { uint n; } public void Go() { Add(); } void Add(B b) { b.n++; }")
            .Problems.Select(p => p.Problem),
        Has.Some.Contains("sizes is declared in b too, and the host finds it by its name"));

    [Test]
    public void ABareNameTwoModulesShareIsRefused()
    {
        const string use = "singleton Game { uint n; } void Frame() { A(); } void A(Game g) { g.n = pick(1u); }";
        const string one = "public uint pick(uint n) { return n; }", two = "public uint pick(uint n) { return n + 1u; }";
        Assert.That(Compiled($"module a; using b; using c; {use}", $"module b; {one}", $"module c; {two}").Problems.Select(p => p.Problem),
            Has.Some.Contains("pick is public in b and c: use one 'as' an alias"));
        Assert.That(Compiled($"module a; using b; using c as c; {use.Replace("pick", "c.pick")}", $"module b; {one}", $"module c; {two}").Problems.Select(p => p.Message), Is.Empty);
    }
}
