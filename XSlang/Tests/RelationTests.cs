using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Relations: their declarations and keys.</summary>
public sealed class RelationTests
{
    private static XsFile Parse(string text) => Parser.ParseFile("t.xs", text);

    [Test]
    public void RelationsParseWithAndWithoutACapacity()
    {
        XsFile file = Parse("""
            relation Buff by kind { uint kind; float left; }
            public relation Aim[64] by target { Entity target; float speed; }
            """);
        var buff = (RelationItem)file.Items[0];
        Assert.That((buff.Name, buff.Key, buff.IsPublic, buff.Capacity), Is.EqualTo(("Buff", "kind", false, (string?)null)));
        Assert.That(buff.Body.Of(file.Text).Trim(), Is.EqualTo("uint kind; float left;"));
        var aim = (RelationItem)file.Items[1];
        Assert.That((aim.Name, aim.Key, aim.IsPublic, aim.Capacity), Is.EqualTo(("Aim", "target", true, "64")));
    }

    [Test]
    public void ARelationWithoutAKeyIsRefused() =>
        Assert.That(() => Parse("relation Buff { uint kind; }"), Throws.InstanceOf<XsError>().With.Message.Contains("names its key field"));

    [TestCase("uint kind; float left;", "kind", "uint")]
    [TestCase("float left = 1.0; Entity target;", "target", "Entity")]
    [TestCase("int slot; float4 tint = float4(1.0, 1.0, 1.0, 1.0);", "slot", "int")]
    public void TheKeyFieldsTypeIsFound(string body, string key, string type) =>
        Assert.That(RelationKeys.TypeOf(body, key), Is.EqualTo(type));

    [TestCase("uint", true)]
    [TestCase("int", true)]
    [TestCase("Entity", true)]
    [TestCase("BuffKind", true)]
    [TestCase("float", false)]
    [TestCase("uint2", false)]
    [TestCase("uint64_t", false)]
    [TestCase("bool", false)]
    public void AKeyIsOneWholeNumberOrAnEntity(string type, bool fits) => Assert.That(RelationKeys.Fits(type), Is.EqualTo(fits));

    [TestCase("relation Buff by nope { uint kind; }", "isn't one of its fields")]
    [TestCase("relation Soft by weight { float weight; }", "32-bit whole number")]
    public void AKeyThatCantBeIsRefused(string relation, string problem)
    {
        CompileResult result = FrameCompiler.CompileFrontEnd([("t.xs", relation)], []);
        Assert.That(result.Problems.Single().Problem, Does.Contain(problem));
    }

    [Test]
    public void TheIrCarriesRelationsAndTheirKeys()
    {
        SpineIr ir = FrameCompiler.CompileFrontEnd([("t.xs", """
            relation Buff[128] by kind { uint kind; float left; }
            relation Aim by target { Entity target; }
            """)], []).Ir!;
        Assert.That(ir.Relations.Select(r => (r.Name, r.Key, r.KeyType, r.CapacityExpr, r.IsLink)),
            Is.EqualTo(new[] { ("Buff", "kind", "uint", (string?)"128", false), ("Aim", "target", "Entity", (string?)null, true) }));
    }
}
