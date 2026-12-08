using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>The Paint layer: each word's role, from what the parser read and what the word means.</summary>
public sealed class PaintTests
{
    private const string Stack = """
        image float4 shown;
        list uint keys[4];
        resource uint count;
        component Spark { float age; };
        query living = entity with Spark max 64;
        float helper(float x) { return x * 0.5; }
        float4 look(ItemInput f, uint n) { float frame = 1; float row = 2; return lerp(row, frame, helper(1)); }
        system clear each i < 4 out keys { keys[i] = 0; }
        system bent after clear each n < 9 in count
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster grid(31, 17) of corner
            each fragment ItemInput f
            {
                merge look(f, n) into frame with blend add;
            }
        }
        system bear of Sim each i < count max 64 in count { Entity e = spawn; add Spark(0) to e; if (e is none) return; }
        system move of Sim each entity e (inout Spark s) from living { if (s.age > 1) despawn e; }
        system dots each k given by host { ItemVertex corner(uint c) { return item.corner(c); } raster 4 corners of corner as strip each fragment ItemInput f { merge 1 into frame; } }
        system mesh launch grid(8, 6) cell c count 2 each meshlet m (13 corners, 12 triangles) { raster m each fragment ItemInput f { merge 1 into frame; } }
        """;

    /// <summary>The role of the <paramref name="nth"/> word <paramref name="text"/> on line <paramref name="line"/> (from 1); null for none.</summary>
    private static WordRole? RoleOf(int line, string text, int nth = 0)
    {
        Analysis analysis = Analysis.Of([("t.xs", Stack)]);
        Friflo.Engine.ECS.Entity word = Analysis.Words(analysis.Files.First())
            .Where(word => word.GetComponent<Lexeme>().Token is { } token && token.Line == line && token.Text == text).ElementAt(nth);
        return word.HasComponent<Role>() ? word.GetComponent<Role>().Value : null;
    }

    [TestCase(12, "grid")]
    [TestCase(12, "of")]
    [TestCase(15, "into")]
    [TestCase(15, "frame")]
    [TestCase(15, "with")]
    [TestCase(15, "blend")]
    [TestCase(18, "max")]
    [TestCase(18, "spawn")]
    [TestCase(18, "to")]
    [TestCase(18, "none")]
    [TestCase(19, "entity")]
    [TestCase(19, "despawn")]
    [TestCase(20, "given")]
    [TestCase(20, "host")]
    [TestCase(20, "corners")]
    [TestCase(20, "strip")]
    [TestCase(21, "cell")]
    [TestCase(21, "count")]
    [TestCase(21, "triangles")]
    [TestCase(5, "entity")]
    [TestCase(5, "max")]
    public void AWordTheParserReadAsXSlangsIsAKeyword(int line, string text) =>
        Assert.That(RoleOf(line, text), Is.EqualTo(WordRole.Keyword));

    [TestCase(7, "frame", 0)]
    [TestCase(7, "row", 0)]
    [TestCase(7, "frame", 1)]
    public void TheSameWordElsewhereIsNotOne(int line, string text, int nth) =>
        Assert.That(RoleOf(line, text, nth), Is.Not.EqualTo(WordRole.Keyword));

    [TestCase(9, "bent", WordRole.System)]
    [TestCase(9, "clear", WordRole.System)]
    [TestCase(6, "helper", WordRole.Function)]
    [TestCase(7, "helper", WordRole.Function)]
    [TestCase(13, "fragment", WordRole.Fragment)]
    [TestCase(15, "look", WordRole.Fragment)]
    [TestCase(7, "look", WordRole.Fragment)]
    [TestCase(9, "count", WordRole.Value)]
    [TestCase(8, "keys", WordRole.Value)]
    [TestCase(19, "living", WordRole.Value)]
    [TestCase(19, "Spark", WordRole.Type)]
    [TestCase(4, "Spark", WordRole.Type)]
    [TestCase(7, "frame", WordRole.Value)]
    [TestCase(7, "n", WordRole.Value)]
    [TestCase(8, "i", WordRole.Value)]
    [TestCase(19, "s", WordRole.Value)]
    public void ANameIsWhatItMeans(int line, string text, WordRole role) =>
        Assert.That(RoleOf(line, text), Is.EqualTo(role));

    [Test]
    public void AnEnumIsATypeAndItsCasesAreValues()
    {
        const string text = """
            enum Kind : uint { Caption, Meter = 4, Toggle };
            uint pick(Kind kind) { return kind == Kind.Meter ? 1 : 0; }
            """;
        Analysis analysis = Analysis.Of([("t.xs", text)]);
        WordRole? Role(int line, string word, int nth = 0) => Analysis.Words(analysis.Files.First())
            .Where(found => found.GetComponent<Lexeme>().Token is { } token && token.Line == line && token.Text == word).ElementAt(nth)
            is var w && w.HasComponent<Role>() ? w.GetComponent<Role>().Value : null;

        Assert.That(Role(1, "Kind"), Is.EqualTo(WordRole.Type));
        Assert.That(Role(1, "Caption"), Is.EqualTo(WordRole.Value));
        Assert.That(Role(1, "Meter"), Is.EqualTo(WordRole.Value));
        Assert.That(Role(1, "Toggle"), Is.EqualTo(WordRole.Value));
        Assert.That(Role(2, "Kind"), Is.EqualTo(WordRole.Type));
        Assert.That(Role(2, "kind", 1), Is.EqualTo(WordRole.Value));
        Assert.That(Role(2, "Kind", 1), Is.EqualTo(WordRole.Type));
        Assert.That(Role(2, "Meter"), Is.EqualTo(WordRole.Value));
        Assert.That(Names.Of([text]).Types, Does.Contain("Kind"));
    }

    [Test]
    public void NewKeywordsAndShorthandsPaintProperly()
    {
        const string text = """
            uniform int mode;
            system setup once { }
            when mode
            {
                system q once
                {
                    ItemVertex corner(uint k) { return item.corner(k); }
                    raster quad of corner
                    each fragment f { merge f.colour into frame; }
                }
            }
            else
            {
                system plain once
                {
                    raster item
                    each fragment i { merge i.colour into frame; }
                }
            }
            tree.run() after setup;
            """;
        Analysis analysis = Analysis.Of([("t.xs", text)]);
        WordRole? Role(int line, string word, int nth = 0) => Analysis.Words(analysis.Files.First())
            .Where(found => found.GetComponent<Lexeme>().Token is { } token && token.Line == line && token.Text == word).ElementAt(nth)
            is var w && w.HasComponent<Role>() ? w.GetComponent<Role>().Value : null;

        Assert.That(Role(3, "when"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(3, "mode"), Is.EqualTo(WordRole.Value));
        Assert.That(Role(8, "raster"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(8, "quad"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(8, "of"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(8, "corner"), Is.EqualTo(WordRole.Function));
        Assert.That(Role(9, "fragment"), Is.EqualTo(WordRole.Fragment));
        Assert.That(Role(9, "f", 0), Is.EqualTo(WordRole.Value));
        Assert.That(Role(9, "f", 1), Is.EqualTo(WordRole.Value));
        Assert.That(Role(12, "else"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(16, "raster"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(16, "item"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(17, "i", 0), Is.EqualTo(WordRole.Value));
        Assert.That(Role(17, "i", 1), Is.EqualTo(WordRole.Value));
        Assert.That(Role(20, "after"), Is.EqualTo(WordRole.Keyword));
        Assert.That(Role(20, "setup"), Is.EqualTo(WordRole.System));
    }
}
