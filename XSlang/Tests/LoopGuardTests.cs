using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary>Loop guards: every for and while condition led by the guard, each loop's line kept, unrolled loops left be.</summary>
[TestFixture]
public sealed class LoopGuardTests
{
    [Test]
    public void ForAndWhileConditionsAreGuardedOnTheirLines()
    {
        const string code = """
            {
                for (uint i = 0u; i < n; i++) { total += i; }
                while (x > 1.0) x *= 0.5;
                for (;;) { break; }
                do { y++; } while (y < 4);
            }
            """;
        string file = "// first\n" + code;
        var sites = new List<SpineLoopSite>();
        string guarded = SpineLoopGuards.Guard(code, file, file.IndexOf('{'), "a.xs", sites);

        Assert.That(guarded, Does.Contain("for (uint i = 0u; _spineLoopOk(0u) && (i < n); i++)"));
        Assert.That(guarded, Does.Contain("while (_spineLoopOk(1u) && (x > 1.0))"));
        Assert.That(guarded, Does.Contain("for (; _spineLoopOk(2u);)"));
        Assert.That(guarded, Does.Contain("while (_spineLoopOk(3u) && (y < 4))"));
        Assert.That(sites.Select(site => site.Line), Is.EqualTo(new[] { 3, 4, 5, 6 }));
        Assert.That(sites.All(site => site.Label == "a.xs"));
    }

    [Test]
    public void UnrolledLoopsCommentsAndNamesAreLeftAlone()
    {
        const string code = """
            {
                [unroll] for (int k = 0; k < 4; k++) { a += k; }
                // while (true) in a comment
                float forward = whileish(1.0);
            }
            """;
        var sites = new List<SpineLoopSite>();
        string guarded = SpineLoopGuards.Guard(code, code, 0, "b.xs", sites);
        Assert.That(guarded, Is.EqualTo(code));
        Assert.That(sites, Is.Empty);
    }

    [Test]
    public void AGuardedBuildListsItsLoopsAndAPlainOneNone()
    {
        const string src = """
            system spin once {
                uint n = 0u;
                while (n < 10u) n++;
            }
            """;
        CompileResult guarded = SpineCompiler.CompileFrontEnd([("s.xs", src)], guardLoops: true);
        Assert.That(guarded.Ir!.LoopSites, Is.EqualTo(new[] { new SpineLoopSite("s.xs", 3) }));
        Assert.That(guarded.Ir.Doll1Systems.Single().BodyText, Does.Contain("_spineLoopOk(0u)"));
        Assert.That(SpineCompiler.CompileFrontEnd([("s.xs", src)]).Ir!.LoopSites, Is.Empty);
    }
}
