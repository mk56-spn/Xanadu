using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's words in the editor's remaining text guessers: never mistaken for a declaration.</summary>
[TestFixture]
public sealed class XsWordsTests
{
    [Test]
    public void ANameAfterAStatementWordIsUsedNotDeclared()
    {
        string[] lines =
        [
            "image float4 shown;",
            "system paint each pixel px in shown",
            "{",
            "    ItemVertex corner(uint k) { return item.corner(k); }",
            "    raster grid(4, 4) of corner",
            "    each fragment ItemInput f",
            "    {",
            "        merge look(f) into frame;",
            "    }",
            "}",
            "float4 look(ItemInput i) { return 1; }",
            "present(shown);",
        ];

        Assert.That(SlangUnused.Find(lines).Select(faded => lines[faded.Line][faded.Column..(faded.Column + faded.Length)]),
            Has.None.AnyOf("look", "frame", "grid"));
        Assert.That(XsWords.BeforeAName, Does.Contain("quad").And.Contain("item"));
    }
}
