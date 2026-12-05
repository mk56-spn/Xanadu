using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>The checks that need no Slang, and plain Slang out with lines kept.</summary>
public sealed class CheckAndEmitTests
{
    private static XsProgram Program(string text) => Parser.Parse([("t.xs", text)]);

    private static XsError? Problem(string text) => Assert.Throws<XsError>(() => Checks.Run(Program(text)));

    [Test]
    public void ADeclaredProgramPasses()
    {
        Assert.DoesNotThrow(() => Checks.Run(Program("""
            [Cached] image float4 far;
            image float4 shown;
            float tangle(float2 p) { return 0; }
            system measure each pixel px in far { px.value = tangle(px.centred); }
            system light each pixel px in shown reads far { px.value = filtered(far, 1, 2); }
            present(shown);
            """)));
    }

    [Test]
    public void UndeclaredUseIsAnError() =>
        Assert.That(Problem("""
            image float4 far;
            image float4 shown;
            system light each pixel px in shown { px.value = far[px.at]; }
            """)!.Message, Does.Contain("light uses far without saying so"));

    [Test]
    public void UseThroughAFunctionOrStructCounts()
    {
        Assert.That(Problem("""
            image float4 scene;
            image float4 shown;
            struct Drawn { float4 at(float2 uv) => scene[uint2(uv)]; };
            system look each pixel px in shown { Drawn d; px.value = d.at(0); }
            """)!.Message, Does.Contain("look uses scene"));
    }

    [Test]
    public void AFieldIsNotAName() =>
        Assert.DoesNotThrow(() => Checks.Run(Program("""
            resource Marble marble;
            image float4 shown;
            system look each pixel px in shown reads marble { px.value = px.canvas.shown + marble.at.x; }
            """)));

    [Test]
    public void TheCountOfAnIndexDomainIsRead() =>
        Assert.That(Problem("""
            resource Births births;
            system bear each i < births.due max 10 { }
            """)!.Message, Does.Contain("bear uses births"));

    [Test]
    public void ReadsMustNameSomething() =>
        Assert.That(Problem("system a once reads nothing { }")!.Message, Does.Contain("nothing"));

    [Test]
    public void PreviousNamesAnImage() =>
        Assert.That(Problem("list float a[2];\n[History(a)] image float4 b;")!.Line, Is.EqualTo(2));

    [Test]
    public void MergeBelongsInAFragmentBlock() =>
        Assert.That(Problem("system s each i < 4 { merge 1 into frame; }")!.Message, Does.Contain("each fragment"));

    [Test]
    public void PlainKeepsEveryLine()
    {
        const string text = "import xanadu;\nconst float A = 1;\nimage float4 shown;\nsystem s each pixel px in shown\n{\n    px.value = A;\n}\nfloat4 f() { return A; }\n";
        XsFile file = Parser.ParseFile("t.xs", text);
        string plain = Emit.Plain(file);
        Assert.That(plain.Split('\n'), Has.Length.EqualTo(text.Split('\n').Length));
        Assert.That(plain, Does.Contain("static const float A = 1;"));
        Assert.That(plain.Split('\n')[7], Is.EqualTo("float4 f() { return A; }"));
        Assert.That(plain, Does.Not.Contain("system"));
    }

    [Test]
    public void BodiesLowerStatementsInPlace()
    {
        XsFile file = Parser.ParseFile("t.xs", "system s each i < 4\n{\n    despawn e;\n    x = 1;\n}");
        string body = Emit.Body(file, (SystemItem)file.Items[0], (statement, written) => "world.despawn(e);");
        Assert.That(body, Is.EqualTo("\n    world.despawn(e);\n    x = 1;\n"));
    }
}
