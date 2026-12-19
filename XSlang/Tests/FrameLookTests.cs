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
            [Blend(Premultiplied)] colour NoteLook(Note n, in Tint t, Frozen, Entity e, Theme theme,
                Pixel px, in Backdrop b)
            {
                if (n.time > 2.0) return t.colour * theme.ink;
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
        Assert.That(body.Text, Does.Contain("_n_NoteTime.time > 2.0").And.Contain("return t.colour * _spineSingle_Theme.slot(0u)[0].ink;"));
        SpineFragmentSystem plain = ir.FragmentSystems.Single(f => f.Name == "Plain");
        Assert.That((plain.Opaque, plain.OrderDepth, plain.Merges.Single().Blend), Is.EqualTo((true, true, MergeBlend.Replace)));
        Assert.That(plain.Domain.Without, Is.EqualTo(new[] { "Frozen" }));
    }

    [Test]
    public void ALookOnlyDraws()
    {
        Refuses("float4 L(ref Tint t, Pixel px) { return t.colour; }", "L: a look only draws: take 'in Tint', not 'ref'");
        Refuses("float4 L(in Tint t, Theme s, Pixel px) { s.n++; return t.colour; }", "L: a look only draws: it can't write s.n");
        Refuses("float4 L(in Tint t, Theme s, Pixel px) { s.ink = t.colour; return t.colour; }", "L: a look only draws: it can't write s.ink");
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
    public void ConditionsAndCountsReadTheWorld()
    {
        SpineIr ir = Ir("""
            void Frame(Theme t) { if (Count<Note>() > 3u && Count<Tint>() < t.n) A(); }
            [Threads(Count<Frozen>() + t.n)] void A(uint i, Theme t) { t.n += i; }
            """);
        Assert.That(ir.Doll1Systems.Single(s => s.Name == "_spineTest0").BodyText,
            Does.Contain("_spineCount(_spineTagBit_Note) > 3u && _spineCount(_spineCompBit_Tint) < _spineSingle_Theme.slot(0u)[0].n"));
        var counted = (IndexDomain)ir.Doll1Systems.Single(s => s.Name.StartsWith("A__")).Domain;
        Assert.That(counted.Count, Is.EqualTo("_spineCount(_spineTagBit_Frozen) + _spineSingle_Theme.slot(0u)[0].n"));
    }
}
