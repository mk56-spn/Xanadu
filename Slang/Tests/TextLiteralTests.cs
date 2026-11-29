using System;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

public class TextLiteralTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void ALiteralIsItsLengthAndItsCharactersPacked() => Assert.That(
        TextLiterals.Lower("t", """Text t = text("ABCDE"); // text("not this")"""),
        Is.EqualTo("""Text t = Text.packed(5u, 1145258561u, 69u, 0u, 0u, 0u); // text("not this")"""));

    [Test]
    public void ACommentMarkerInsideAStringIsNotAComment() => Assert.That(
        TextLiterals.Lower("t", """f(text("/*"), text("\""));"""),
        Is.EqualTo("f(Text.packed(2u, 10799u, 0u, 0u, 0u, 0u), Text.packed(1u, 34u, 0u, 0u, 0u, 0u));"));

    [TestCase("""text("123456789012345678901")""", "20 characters")]
    [TestCase("""text("é")""", "plain ASCII")]
    public void ABadLiteralSaysWhy(string source, string why) =>
        Assert.That(Assert.Throws<InvalidOperationException>(() => TextLiterals.Lower("t", source))!.Message, Does.Contain(why));

    [Test]
    public void ATextCompilesAndDraws() => Assert.That(
        () => SlangShaders.CompileEffectBody("text", """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                Text t = text("x").appended(uint(time)).appended(-1).appended(time, 2);
                return float4(Label(t, 40).filled() + Letter(t, 0, 40).filled());
            }
            """),
        Throws.Nothing);
}
