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
        float4 look(ItemInput f, uint n) { float frame = 1; float row = 2; return lerp(row, frame, 0.5); }
        system clear each i < 4 writes keys { keys[i] = 0; }
        system bent after clear each n < 9 reads count
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster grid(31, 17) of corner
            each fragment ItemInput f
            {
                merge look(f, n) into frame with blend add;
            }
        }
        system bear in Sim each i < count max 64 reads count { Entity e = spawn; add Spark(0) to e; if (e is none) return; }
        system move in Sim each entity e (inout Spark s) in living { if (s.age > 1) despawn e; }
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

    [TestCase(11, "grid")]
    [TestCase(11, "of")]
    [TestCase(14, "into")]
    [TestCase(14, "frame")]
    [TestCase(14, "with")]
    [TestCase(14, "blend")]
    [TestCase(17, "max")]
    [TestCase(17, "spawn")]
    [TestCase(17, "to")]
    [TestCase(17, "none")]
    [TestCase(18, "entity")]
    [TestCase(18, "despawn")]
    [TestCase(19, "given")]
    [TestCase(19, "host")]
    [TestCase(19, "corners")]
    [TestCase(19, "strip")]
    [TestCase(20, "cell")]
    [TestCase(20, "count")]
    [TestCase(20, "triangles")]
    [TestCase(5, "entity")]
    [TestCase(5, "max")]
    public void AWordTheParserReadAsXSlangsIsAKeyword(int line, string text) =>
        Assert.That(RoleOf(line, text), Is.EqualTo(WordRole.Keyword));

    [TestCase(6, "frame", 0)]
    [TestCase(6, "row", 0)]
    [TestCase(6, "frame", 1)]
    public void TheSameWordElsewhereIsNotOne(int line, string text, int nth) =>
        Assert.That(RoleOf(line, text, nth), Is.Not.EqualTo(WordRole.Keyword));

    [TestCase(8, "bent", WordRole.System)]
    [TestCase(8, "clear", WordRole.System)]
    [TestCase(14, "look", WordRole.Function)]
    [TestCase(6, "look", WordRole.Function)]
    [TestCase(8, "count", WordRole.Value)]
    [TestCase(7, "keys", WordRole.Value)]
    [TestCase(18, "living", WordRole.Value)]
    [TestCase(18, "Spark", WordRole.Type)]
    [TestCase(4, "Spark", WordRole.Type)]
    public void ANameIsWhatItMeans(int line, string text, WordRole role) =>
        Assert.That(RoleOf(line, text), Is.EqualTo(role));
}
