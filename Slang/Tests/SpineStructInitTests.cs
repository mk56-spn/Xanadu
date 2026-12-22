using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>How a component written with its values fills its fields (<see cref="SpineStructInit"/>).</summary>
[TestFixture]
public sealed class SpineStructInitTests
{
    [TestCase("", "Stack _av = {};")]
    [TestCase("1, 22", "Stack _av = { 1, 22 };")]
    [TestCase("gap: 22", "Stack _av = {  }; _av.gap = 22;")]
    [TestCase("1, float2(2, 3), align: a ? b : c", "Stack _av = { 1, float2(2, 3) }; _av.align = a ? b : c;")]
    public void ValuesFillTheirFields(string args, string slang) => Assert.That(SpineStructInit.Lower("Stack", args), Is.EqualTo(slang));

    [Test]
    public void AnUnnamedValueAfterANamedOneIsAnError() =>
        Assert.That(SpineStructInit.Lower("Stack", "gap: 22, 1"), Does.Contain("static_assert(false").And.Contains("comes before the named ones"));
}
