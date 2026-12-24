using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>The <c>scene</c> declaration: names a scene file under Assets/Scenes; its name is a uint constant, its index in the plan's scene list.</summary>
[TestFixture]
public sealed class SceneTests
{
    [Test]
    public void ASceneDeclarationNamesAFileAndGetsAnIndex()
    {
        XsFile file = Parser.ParseFile("s.xs", "scene Level = \"learn/scene\";\nscene Prefab = \"prefabs/box\";\n");
        SceneItem[] scenes = [.. file.Items.OfType<SceneItem>()];
        Assert.That(scenes.Select(s => (s.Name, s.File)), Is.EqualTo(new[] { ("Level", "learn/scene"), ("Prefab", "prefabs/box") }));
        SpineIr ir = FrameCompiler.CompileFrontEnd([("s.xs", file.Text)], []).Ir!;
        Assert.That(ir.Scenes, Is.EqualTo(new[] { "learn/scene", "prefabs/box" }));
        Assert.That(ir.Helpers.Single(h => h.Name == "Prefab").Text, Does.Contain("static const uint Prefab = 1u;"));
    }

    [Test]
    public void APathOutOfScenesIsRefused()
    {
        Assert.That(() => Parser.ParseFile("s.xs", "scene Bad = \"../outside\";\n"), Throws.InstanceOf<XsError>().With.Message.Contains("Assets/Scenes"));
        Assert.That(() => Parser.ParseFile("s.xs", "scene Bad = \"\";\n"), Throws.InstanceOf<XsError>().With.Message.Contains("quotes"));
    }
}
