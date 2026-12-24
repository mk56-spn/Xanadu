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
        void Start() { Make(); }
        void Make() { cmd.Spawn(NewStack); }
        void Frame() { }
        """;

    private const string New = """
        tag Orbit;
        void Start() { Make(); }
        void Make() { cmd.Spawn(Orbit); }
        void Frame() { }
        """;

    [Test]
    public void TheOldTagMapsToTheRenamedOne()
    {
        SpinePlan from = SpineBackend.CompileFrames([("old.xs", Old)]), to = SpineBackend.CompileFrames([("new.xs", New)]);
        var renamed = new Dictionary<string, string> { ["NewStack"] = "Orbit" };
        SpineWorldShape shape = SpineWorldShape.Of(from).Renamed(renamed);

        Assert.That(shape.Tags.Select(t => t.Name), Does.Contain("Orbit").And.Not.Contain("NewStack"));
        uint[] t = SpineCarryCodegen.Table(shape.World, shape.Components, shape.Tags, shape.Prefabs, to, new SpineCarryCodegen.From(1ul, 2ul, 3ul, 4ul, 64));
        int old = from.Tags.Single(g => g.Name == "NewStack").Kind;
        Assert.That(t[SpineCarryCodegen.HeaderWords + SpineCarryCodegen.KindWords * old], Is.EqualTo((uint)to.Tags.Single(g => g.Name == "Orbit").Kind));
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
