using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Looks, and what conditions and thread counts read (Docs/xslang/frame-lists.md §5.1, §5.3).</summary>
public sealed class FrameLookTests
{
    private const string World = """
        component Tint { float4 colour; }
        component NoteTime { float time; }
        tag Frozen;
        event Hit { uint place; }
        singleton Theme { float4 ink; uint n; }
        prefab Note { NoteTime; Tint(float4(1, 1, 1, 1)); Target(0); DrawRect(float4(0, 0, 4, 4)); DrawOrder(2); }

        """;

    private static string[] Problems(string source) => [.. FrameProgramTests.Read(World + source).Problems.Select(p => p.Problem)];

    private static SpineIr Ir(string source)
    {
        CompileResult result = FrameCompiler.CompileFrontEnd([("m.xs", World + source)], []);
        Assert.That(result.Problems.Select(p => p.Message), Is.Empty);
        return result.Ir!;
    }

    private static void Refuses(string source, string words) => Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    [Test]
    public void ALookIsAFragmentSystemOverWhatItTakes()
    {
        SpineIr ir = Ir("""
            [Blend(Premultiplied)] colour NoteLook(Note n, in Tint t, Frozen, Entity e,
                Pixel px, in Backdrop b)
            {
                if (n.time > 2.0) return t.colour * Theme.ink;
                return b.sampleLod(px.uv, 0.0);
            }
            [Opaque] [OrderDepth] float4 Plain(in Tint t, !Frozen, Pixel px) { return t.colour; }
            """);
        SpineFragmentSystem look = ir.FragmentSystems.Single(f => f.Name == "NoteLook");
        Assert.That(look.ReadsBackdrop, Is.True);
        Assert.That(look.Merges.Single().Blend, Is.EqualTo(MergeBlend.Premultiplied));
        Assert.That(look.Domain.With, Is.EquivalentTo(new[] { "Note", "Frozen" }));
        Assert.That(look.Domain.Columns.Select(c => c.Type), Is.EqualTo(new[] { "Tint", "NoteTime" }));
        SpineHelper body = ir.Helpers.Single(h => h.Name == "_spineLook_NoteLook");
        Assert.That(body.Text, Does.Contain("_n_NoteTime.time > 2.0").And.Contain("return t.colour * _spineSingle_Theme[0].ink;"));
        SpineFragmentSystem plain = ir.FragmentSystems.Single(f => f.Name == "Plain");
        Assert.That((plain.Opaque, plain.OrderDepth, plain.Merges.Single().Blend), Is.EqualTo((true, true, MergeBlend.Replace)));
        Assert.That(plain.Domain.Without, Is.EqualTo(new[] { "Frozen" }));
    }

    [Test]
    public void ALookOnlyDraws()
    {
        Refuses("float4 L(ref Tint t, Pixel px) { return t.colour; }", "L: a look only draws: take 'in Tint', not 'ref'");
        Refuses("float4 L(in Tint t, Pixel px) { Theme.n++; return t.colour; }", "L: a look only draws: it can't write Theme.n");
        Refuses("float4 L(in Tint t, Pixel px) { Theme.ink = t.colour; return t.colour; }", "L: a look only draws: it can't write Theme.ink");
        Refuses("[Blend(Screen)] float4 L(in Tint t, Pixel px) { return t.colour; }", "a look blends by Mix, Premultiplied");
        Refuses("[Blend(Add)] [Opaque] float4 L(in Tint t, Pixel px) { return t.colour; }", "so it takes no [Blend]");
        Refuses("float4 L(Note n, Pixel px) { return n.missing; }", "no component of Note has a field missing");
    }

    [Test]
    public void TheEnginesComponentsAreNamedWithoutAUse()
    {
        Assert.That(Problems("void Frame() { A(); } void A(Entity e, in DrawRect r, FillsTarget, ref DrawOrder o) { o.order = uint(r.rect.x); cmd.Add(e, Target(e)); }"), Is.Empty);
        Refuses("component DrawOrder { uint mine; }", "DrawOrder is the engine's: name it something else");
    }

    [Test]
    public void AConditionCallsHelpersWithArguments()
    {
        const string helpers = "bool over(uint n) { return Theme.n > n; } bool ended() { return Theme.n == 9u; } void A() { Theme.n++; } ";
        SpineIr ir = Ir(helpers + "void Frame() { if (over(3u) && !over(5u) && ended()) A(); }");
        Assert.That(ir.Doll1Systems.Single(s => s.Name == "_spineTest_m_Frame_0").BodyText,
            Does.Contain("over(3u) && !over(5u) && ended()"), "what only reads is worked out in the condition");
        ir = Ir(helpers + "bool next() { return Theme.n++ > 2u; } void Frame() { if (over(3u) && next()) A(); if (ended()) A(); }");
        Assert.That(ir.Doll1Systems.Single(s => s.Name == "_spineTest_m_Frame_0").BodyText, Does.Contain("over(3u) && (_spineFrameWords[_spineWordAt_next__0] != 0u)"), "what writes is a step of its own");
        Refuses(helpers + "bool next(uint n) { return Theme.n++ > n; } void Frame() { if (next(2u)) A(); if (ended()) A(); }", "a condition only reads, but next writes Theme.n");
        Refuses(helpers + "bool gone(uint n) { cmd.Emit(Hit(n)); return true; } void Frame() { if (gone(1u)) A(); ended(); }", "a condition only reads, but gone gives cmd.Emit");
        Refuses(helpers + "void Frame() { if (over(missing)) A(); ended(); }", "reads missing");
    }

    [Test]
    public void ASystemMayBeOneHelpersCall()
    {
        FrameProgram program = FrameProgramTests.Read(World + "const uint Most = 4u; void put(uint n) { Theme.n = n; } "
            + "void Frame() { A(); B(); C(); } void A() { put(3u); } void B() { put(Most); } void C() { A(); B(); }");
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(program.Functions.Select(f => (f.Name, f.Role)), Is.EquivalentTo(new[]
        {
            ("put", FunctionRole.Helper), ("Frame", FunctionRole.List), ("A", FunctionRole.System), ("B", FunctionRole.System), ("C", FunctionRole.List),
        }));
    }

    [Test]
    public void AnEngineModulesBeforeFrameRunsFirst()
    {
        const string engine = "module engine.clock;\npublic singleton Clock { uint n; }\nvoid BeforeFrame() { Tick(); }\nvoid Tick() { Clock.n++; }\npublic bool late() { return Clock.n > 9u; }";
        string[] Steps(params string[] files)
        {
            FrameProgram program = FrameProgramTests.Read(files);
            Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
            return [.. program.FrameRow!.Steps.Select(s => s.Path)];
        }

        Assert.That(Steps("module game;\nusing engine.clock;\nvoid Frame() { A(); }\nvoid A() { if (late()) Clock.n = 0u; }", engine),
            Is.EqualTo(new[] { "engine.clock.BeforeFrame/Tick", "Frame/A" }));
        Assert.That(Steps("module game;\nusing engine.clock;\nvoid Frame() { A(); }\nvoid A() { if (late()) Clock.n = 0u; }",
            "module engine.clock;\npublic singleton Clock { uint n; }\nvoid BeforeFrame() { Clock.n++; }\npublic bool late() { return Clock.n > 9u; }"),
            Is.EqualTo(new[] { "engine.clock.BeforeFrame", "Frame/A" }));
        Refuses("void BeforeFrame() { A(); } void A() { Theme.n++; } void Frame() { B(); } void B() { Theme.n++; }", "list BeforeFrame never runs");
    }

    [Test]
    public void ConditionsAndCountsReadTheWorld()
    {
        SpineIr ir = Ir("""
            void Frame() { if (Count<Note>() > 3u && Count<Tint>() < Theme.n) A(); }
            [Threads(Count<Frozen>() + Theme.n)] void A(uint i) { Theme.n += i; }
            """);
        Assert.That(ir.Doll1Systems.Single(s => s.Name == "_spineTest_m_Frame_0").BodyText,
            Does.Contain("_spineCount(_spineTagBit_Note) > 3u && _spineCount(_spineCompBit_Tint) < _spineSingle_Theme[0].n"));
        var counted = (IndexDomain)ir.Doll1Systems.Single(s => s.Name.StartsWith("A__")).Domain;
        Assert.That(counted.Count, Is.EqualTo("_spineCount(_spineTagBit_Frozen) + _spineSingle_Theme[0].n"));
    }

    [Test]
    public void ALookPassesAnInPlaceComponentDirectlyToAPointerHelper()
    {
        SpineIr ir = Ir("""
            component Table { float rows[4]; }
            float readPtr(Table* t) { return t.rows[0]; }
            float readVal(Table t) { return t.rows[1]; }
            void Frame() { }
            colour TableLook(in Table t, Pixel px) { return float4(readPtr(t), readVal(t), 0.0, 1.0); }
            """);
        string body = ir.Helpers.Single(h => h.Name == "_spineLook_TableLook").Text;
        Assert.That(body, Does.Contain("readPtr(t)").And.Contain("readVal((*t))"));
    }
}
