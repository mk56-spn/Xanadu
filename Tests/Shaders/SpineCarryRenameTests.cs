using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Tests.Shaders;

/// <summary>A stack renamed keeps its world: the old world's tag and system lists go by the new plan's names.</summary>
[TestFixture]
public sealed class SpineCarryRenameTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = Library();

    private const string Old = """
        tag NewStack;
        system new_stack_start once { list uint state[1]; if (state[0] != 0u) return; state[0] = 1u; let e = spawn; add NewStack to e; }
        """;

    private const string New = """
        tag Orbit;
        system orbit_start once { list uint state[1]; if (state[0] != 0u) return; state[0] = 1u; let e = spawn; add Orbit to e; }
        """;

    [Test]
    public void TheOldTagAndListsMapToTheRenamedOnes()
    {
        SpinePlan from = SpineBackend.Compile([("old.xs", Old)]), to = SpineBackend.Compile([("new.xs", New)]);
        var renamed = new Dictionary<string, string> { ["NewStack"] = "Orbit", ["new_stack_start"] = "orbit_start" };
        SpineWorldShape shape = SpineWorldShape.Of(from).Renamed(renamed);

        Assert.That(shape.Tags.Select(t => t.Name), Does.Contain("Orbit").And.Not.Contain("NewStack"));
        Assert.That(shape.Lists.Select(l => l.Name), Is.SupersetOf(to.Lists.Where(l => l.Name.StartsWith("orbit_start__")).Select(l => l.Name)));
        uint[] t = SpineCarryCodegen.Table(shape.World, shape.Components, shape.Tags, shape.Prefabs, to, new SpineCarryCodegen.From(1ul, 2ul, 3ul, 4ul, 64));
        int old = from.Tags.Single(g => g.Name == "NewStack").Kind;
        Assert.That(t[SpineCarryCodegen.HeaderWords + SpineCarryCodegen.KindWords * old], Is.EqualTo((uint)to.Tags.Single(g => g.Name == "Orbit").Kind));
    }

    [Test]
    public void AListWhoseRowTypeChangedIsSaidToStartEmpty()
    {
        static SpinePlan Plan(string type) => SpineBackend.Compile([("kept.xs", $"system keeps once {{ list {type} held[4]; list uint same[4]; held[0] = ({type})1; same[0] = 1u; }}")]);
        using var carry = new SpineCarry(SpineWorldShape.Of(Plan("uint")), null!, null);

        Assert.That(carry.Describe(Plan("float")), Does.EndWith("started empty, its row type changed: keeps.held"));
        Assert.That(carry.Describe(Plan("uint")), Does.Not.Contain("started empty"));
    }

    private static string Library()
    {
        for (var folder = new DirectoryInfo(System.AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string library = Path.Combine(folder.FullName, "Assets", "Shaders", "Library");
            if (File.Exists(Path.Combine(folder.FullName, "Xanadu.sln")) && Directory.Exists(library))
                return library;
        }
        throw new DirectoryNotFoundException("No Assets/Shaders/Library above " + System.AppContext.BaseDirectory);
    }
}
