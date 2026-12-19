using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

public class TextLiteralTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void ALiteralIsItsLengthAndItsCodepointsPacked() => Assert.That(
        TextLiterals.Lower("t", """Text t = text("ABCDE"); // text("not this")"""),
        Is.EqualTo("""Text t = Text.packed(5u, { 65u, 66u, 67u, 68u, 69u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u }); // text("not this")"""));

    [Test]
    public void ACommentMarkerInsideAStringIsNotAComment() => Assert.That(
        TextLiterals.Lower("t", """f(text("/*"), text("\""));"""),
        Is.EqualTo("f(Text.packed(2u, { 47u, 42u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u }), Text.packed(1u, { 34u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u }));"));

    [Test]
    public void UnicodeAndCjkCodepointsAreLoweredAndRecorded()
    {
        int before = TextLiterals.ExtraCount;
        string lowered = TextLiterals.Lower("t", """Text t = text("桜ノ雨");""");
        Assert.That(lowered, Is.EqualTo("Text t = Text.packed(3u, { 26716u, 12494u, 38632u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u });"));
        var extras = new List<int>();
        TextLiterals.CopyExtras(0, extras);
        Assert.That(extras, Does.Contain(0x685C)); // 桜
        Assert.That(extras, Does.Contain(0x30CE)); // ノ
        Assert.That(extras, Does.Contain(0x96E8)); // 雨
        Assert.That(TextLiterals.ExtraCount, Is.GreaterThanOrEqualTo(before));
    }

    [TestCase("""text("123456789012345678901")""", "20 characters")]
    [TestCase("text(\"\t\")", "printable")]
    public void ABadLiteralReportsWhy(string source, string why) =>
        Assert.That(Assert.Throws<InvalidOperationException>(() => TextLiterals.Lower("t", source))!.Message, Does.Contain(why));

    [Test]
    public void ATextWithCjkCompilesAndDraws() => Assert.That(
        () => SlangShaders.CompileEffectBody("text", """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                Text t = text("桜ノ雨 ").appended(uint(time)).appended(-1).appended(time, 2);
                return float4(Label(t, 40).filled() + Letter(t, 0, 40).filled());
            }
            """),
        Throws.Nothing);
}
