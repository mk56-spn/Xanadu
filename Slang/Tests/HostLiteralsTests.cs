using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public class HostLiteralsTests
{
    [Test]
    public void EachDeclarationIsAHostListWithWhatItSaid()
    {
        string lowered = HostLiterals.Lower("t",
            """
            [Words("A, \"b\"", "C]", 16, bold, 120)] List<Glyph> words;
            [Typeset(score, 24)] List<Glyph> scoreText;
            [Screen(960, 540)] List<Screen> table;
            """, out HostList[] lists);

        Assert.That(lowered, Is.EqualTo("[Host] List<Glyph> words;\n[Host] List<Glyph> scoreText;\n[Host] List<Screen> table;"));
        Assert.That(lists[0].Strings, Is.EqualTo(new[] { "A, \"b\"", "C]" }));
        Assert.That(lists[0].Numbers, Is.EqualTo(new[] { 16, 120 }));
        Assert.That(lists[0].Names, Is.EqualTo(new[] { "bold" }));
        Assert.That((lists[1].Kind, lists[1].Names[0]), Is.EqualTo(("Typeset", "score")));
        Assert.That(lists[2].Numbers, Is.EqualTo(new[] { 960, 540 }));
    }

    [Test]
    public void AnXSlangInboxKeepsItsDeclarationAndLosesTheAttribute()
    {
        string lowered = HostLiterals.Lower("t", "[Words(\"Play\", 20, bold)] inbox Glyph label;\n[Screen(960, 540)] inbox Screen table;", out HostList[] lists);
        Assert.That(lowered, Is.EqualTo("inbox Glyph label;\ninbox Screen table;"));
        Assert.That((lists[0].Name, lists[1].Name, lists[1].Kind), Is.EqualTo(("label", "table", "Screen")));
    }

    [TestCase("[Words(16)] List<Glyph> a;")]
    [TestCase("[Words(\"a\", 2000)] List<Glyph> a;")]
    [TestCase("[Screen(960)] List<Screen> a;")]
    public void ABadOneSaysHowToWriteIt(string source) =>
        Assert.That(Assert.Catch(() => HostLiterals.Lower("t", source, out _))!.Message, Does.Contain("error: write [").Or.Contain("error: write"));
}
