using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary><c>string Name = "…" "…";</c>: UTF-8 bytes packed four to a uint, low byte first, and their count.</summary>
[TestFixture]
public sealed class StringTests
{
    private static string Helper(string declaration, string name = "Story") =>
        SpineCompiler.CompileFrontEnd([("s.xs", declaration)]).Ir!.Helpers.Single(helper => helper.Name == name).Text;

    private static byte[] Bytes(string declaration) => ((StringItem)Parser.ParseFile("s.xs", declaration).Items.Single()).Bytes;

    [Test]
    public void PacksFourBytesAWordLowByteFirst() =>
        Assert.That(Helper("string Story = \"abcde\";"),
            Is.EqualTo("static const uint Story[2] = { 0x64636261u, 0x00000065u }; static const uint StoryLength = 5u;"));

    [Test]
    public void AnEmptyStringIsOneZeroWord() =>
        Assert.That(Helper("string Story = \"\";"),
            Is.EqualTo("static const uint Story[1] = { 0x00000000u }; static const uint StoryLength = 0u;"));

    [Test]
    public void AdjacentLiteralsJoinAcrossLines() =>
        Assert.That(Bytes("string Story = \"first \"\n               \"second\"\n  \"!\";"), Is.EqualTo("first second!"u8.ToArray()));

    [Test]
    public void EscapesBecomeTheirBytes() =>
        Assert.That(Bytes("string Story = \"a\\nb\\tc\\\"d\\\\e\\'f\\x41\\xff\";"),
            Is.EqualTo(new byte[] { (byte)'a', 10, (byte)'b', 9, (byte)'c', (byte)'"', (byte)'d', (byte)'\\', (byte)'e', (byte)'\'', (byte)'f', 0x41, 0xFF }));

    [Test]
    public void TextIsUtf8() => Assert.That(Bytes("string Story = \"é\";"), Is.EqualTo(new byte[] { 0xC3, 0xA9 }));

    [Test]
    public void PunctuationInsideALiteralIsText()
    {
        XsFile file = Parser.ParseFile("s.xs", "string Story = \"a;b [c] = #d // e /* f\" \"\\\";\";\ntag After;\n");
        Assert.That(((StringItem)file.Items[0]).Bytes, Is.EqualTo("a;b [c] = #d // e /* f\";"u8.ToArray()));
        Assert.That(file.Items[1], Is.InstanceOf<TagItem>());
    }

    [Test]
    public void ASystemReadsTheWordsAndTheLength()
    {
        const string src = """
            string Story = "hi";
            component Glyph { uint code; }
            system spell each entity e (inout Glyph g)
            {
                g.code = StoryLength > 0u ? Story[0] & 0xFFu : 0u;
            }
            """;
        Assert.That(SpineCompiler.CompileFrontEnd([("s.xs", src)]).Ir, Is.Not.Null);
        Assert.That(Helper(src), Does.EndWith("static const uint StoryLength = 2u;"));
    }

    [Test]
    public void AStringTypedSlangFunctionStaysSlang() =>
        Assert.That(Parser.ParseFile("s.xs", "string name(uint i) { return \"x\"; }\n").Items.Single(), Is.InstanceOf<SlangItem>());

    [TestCase("string Story = Assets;", "double-quoted literals")]
    [TestCase("string Story = 'a';", "double-quoted literals")]
    [TestCase("string Story = \"a\\q\";", "'\\q' is not an escape")]
    [TestCase("string Story = \"a\\x4\";", "\\x takes two hex digits")]
    [TestCase("string Story = \"a\" b;", "double-quoted literals")]
    public void ABadLiteralIsAProblem(string declaration, string message) =>
        Assert.That(() => Parser.ParseFile("s.xs", declaration), Throws.InstanceOf<XsError>().With.Message.Contains(message));
}
