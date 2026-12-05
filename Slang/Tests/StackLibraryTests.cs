using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A library module's <c>[Pass]</c> and <c>[Schedule]</c> functions: read for the plan, blanked for Slang. Stacks reach them through blocks (<see cref="BlockTests"/>).</summary>
[TestFixture]
public sealed class StackLibraryTests
{
    [Test]
    public void AModulesPassesAndSchedulesAreBlankedForSlangOnTheirLines()
    {
        const string module = "module m;\n[Pass(64, over: n)]\npublic void p(uint i, uint n) {}\n[Schedule]\nvoid s(uint n)\n{\n    p(n);\n}\nint after;\n";
        string prepared = StackLibrary.Prepared(module);

        Assert.That(prepared, Does.Not.Contain("[Pass").And.Not.Contain("[Schedule").And.Not.Contain("p(n)"));
        Assert.That(prepared.Split('\n').ToList().IndexOf("int after;"), Is.EqualTo(8));
        Assert.That(StackLibrary.Of("m", module)!.Schedules.Single().Name, Is.EqualTo("s"));
    }
}
