using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XS002 reads a name by its nearest declaration: a float of one function isn't the uint of another.</summary>
[TestFixture]
public sealed class WholeDivisionScopeTests
{
    private static readonly IReadOnlySet<string> Types = new HashSet<string>(SlangSyntax.BuiltInTypes);

    [Test]
    public void AFloatNamedLikeAnEarlierIntIsAFloat()
    {
        const string code = """
            uint count(uint l, uint s) { return l + s; }
            float2 unit(float2 s)
            {
                float l = length(s);
                return s / l;
            }
            """;
        Assert.That(SlangLint.Check(code, Types), Is.Empty);
    }

    [Test]
    public void AnIntNamedLikeAnEarlierFloatIsStillFlagged()
    {
        const string code = """
            float half(float n) { return n / 2.0; }
            float share(int n, int k)
            {
                return n / k;
            }
            """;
        Assert.That(SlangLint.Check(code, Types).Single().Message, Does.StartWith("XS002"));
    }
}
