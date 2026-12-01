using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public class StackDependenciesTests
{
    private const string DeferredShader = """
        import xanadu;

        [Default(1.5)] uniform float exposure;

        struct GBufferOut
        {
            float4 albedo;
        };

        Image<float4> gAlbedo;

        [CoversBox]
        [Draw(shade: shadeLight, blend: mix)]
        ItemVertex light(ItemVertex v) => v;

        float4 shadeLight(ItemInput i)
        {
            float4 a = sampled(gAlbedo).at(i.uv, i.rest.size);
            return float4(a.rgb * exposure, 1);
        }

        void graph()
        {
            light(frame);
        }
        """;

    private const string BrokenFixture = """
        // Must be excluded when imported as a dependency!
        this_must_never_compile_when_imported(
        """;

    private const string MiniStack = """
        import xanadu;

        [Default(0.5)] uniform float gain;
        Image<float4> buf;

        [CoversBox]
        [Draw(shade: fillShade)]
        ItemVertex fill(ItemVertex v) => v;

        float4 fillShade(ItemInput i) => float4(gain, gain, gain, 1);

        void graph()
        {
            fill(buf);
        }
        """;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        SlangShaders.LibraryPath = ShippedLibrary.Path;
        SlangShaders.CacheFolder = ShippedLibrary.RunCache;
    }

    [TearDown]
    public void TearDown() => StackDependencies.Resolver = null;

    private static CompiledShader Compile(string name, string source) =>
        SlangShaders.CompileEffectBody(name, ShaderStack.Compose(name, [new StackFile("graph.slang", source)]));

    [Test]
    public void Declared_ParsesSingletonStackAndDefaultAlias()
    {
        List<StackDependency> deps = StackDependencies.Declared("""
            use singleton Lab/forward_deferred as deferred;
            use stack Lab/mini as mirrorView;
            use Lab/post-grade;
            """);

        Assert.That(deps, Has.Count.EqualTo(3));
        Assert.That(deps[0], Is.EqualTo(new StackDependency("Lab/forward_deferred", "deferred", true)));
        Assert.That(deps[1], Is.EqualTo(new StackDependency("Lab/mini", "mirrorView", false)));
        Assert.That(deps[2], Is.EqualTo(new StackDependency("Lab/post-grade", "post_grade", true)));
    }

    [Test]
    public void SingletonDependency_Compiles_SurfacesUniforms_AndPopulatesGraphGroups()
    {
        StackDependencies.Resolver = path => path == "Pipelines/deferred"
            ? [new StackFile("render.slang", DeferredShader), new StackFile("fixture.slang", BrokenFixture)]
            : null;

        string caller = """
            import xanadu;
            use singleton Pipelines/deferred as deferred;

            [CoversBox]
            [Draw(shade: paintGrass)]
            ItemVertex blades(ItemVertex v) => v;

            deferred.GBufferOut paintGrass(ItemInput i)
            {
                deferred.GBufferOut o;
                o.albedo = float4(0.2, 0.7, 0.2, 1);
                return o;
            }

            void graph()
            {
                blades(deferred.gAlbedo);
                deferred.light(frame);
            }
            """;

        CompiledShader compiled = Compile("Lab/grass_demo", caller);

        Assert.That(compiled.Groups, Has.Length.EqualTo(1));
        Assert.That(compiled.Groups[0].StackPath, Is.EqualTo("Pipelines/deferred"));
        Assert.That(compiled.Groups[0].Alias, Is.EqualTo("deferred"));
        Assert.That(compiled.Groups[0].Singleton, Is.True);

        ShaderParam? exposure = compiled.Params.FirstOrDefault(p => p.Name == "deferred__exposure");
        Assert.That(exposure, Is.Not.Null);
        Assert.That(exposure!.Default.X, Is.EqualTo(1.5f).Within(1e-4f));

        StackGraph graph = StackGraph.Of(compiled).Authored();
        Assert.That(graph.Groups, Has.Count.EqualTo(1));

        GraphPass bladesPass = graph.Passes.Single(p => p.Name == "blades");
        GraphPass lightPass = graph.Passes.Single(p => p.Name == "deferred__light");
        GraphResource gAlbedo = graph.Resources.Single(r => r.Name == "deferred__gAlbedo");

        Assert.That(bladesPass.Group, Is.EqualTo(-1));
        Assert.That(lightPass.Group, Is.EqualTo(0));
        Assert.That(gAlbedo.Group, Is.EqualTo(0));
        Assert.That(StackDependencies.ShortName(lightPass.Name, graph.Groups), Is.EqualTo("light"));
        Assert.That(StackDependencies.QualifiedName(gAlbedo.Name, graph.Groups), Is.EqualTo("deferred.gAlbedo"));
    }

    [Test]
    public void StackInstances_AreIsolated_WithSeparateResourcesAndUniforms()
    {
        StackDependencies.Resolver = path => path == "Lab/mini" ? [new StackFile("mini.slang", MiniStack)] : null;

        string caller = """
            import xanadu;
            use stack Lab/mini as first;
            use stack Lab/mini as second;

            [CoversBox]
            [Draw(shade: combineShade, blend: mix)]
            ItemVertex combine(ItemVertex v) => v;

            float4 combineShade(ItemInput i) =>
                sampled(first.buf).at(i.uv, i.rest.size) + sampled(second.buf).at(i.uv, i.rest.size);

            void graph()
            {
                first.graph();
                second.graph();
                combine(frame);
            }
            """;

        CompiledShader compiled = Compile("Lab/dual", caller);

        Assert.That(compiled.Groups, Has.Length.EqualTo(2));
        Assert.That(compiled.Groups.All(g => !g.Singleton), Is.True);
        Assert.That(compiled.Params.Select(p => p.Name), Does.Contain("first__gain").And.Contain("second__gain"));

        StackGraph graph = StackGraph.Of(compiled).Authored();
        Assert.That(graph.Passes.Single(p => p.Name == "first__fill").Group, Is.EqualTo(0));
        Assert.That(graph.Passes.Single(p => p.Name == "second__fill").Group, Is.EqualTo(1));
        Assert.That(graph.Passes.Single(p => p.Name == "combine").Group, Is.EqualTo(-1));
    }

    [Test]
    public void DiamondSingletonDependency_IsSharedOnce()
    {
        string shared = """
            import xanadu;
            [Size(4)] List<uint> sharedData;
            [Pass(4, over: 4)]
            void seed(uint i) { sharedData[i] = i; }
            """;
        string branchA = """
            import xanadu;
            use singleton Lab/shared as s;
            [Pass(4, over: 4)]
            void stepA(uint i) { s.sharedData[i] = s.sharedData[i] + 1; }
            """;
        string branchB = """
            import xanadu;
            use singleton Lab/shared as s;
            [Pass(4, over: 4)]
            void stepB(uint i) { s.sharedData[i] = s.sharedData[i] * 2; }
            """;

        StackDependencies.Resolver = path => path switch
        {
            "Lab/shared" => [new StackFile("s.slang", shared)],
            "Lab/branch_a" => [new StackFile("a.slang", branchA)],
            "Lab/branch_b" => [new StackFile("b.slang", branchB)],
            _ => null,
        };

        string root = """
            import xanadu;
            use singleton Lab/branch_a as a;
            use singleton Lab/branch_b as b;
            use singleton Lab/shared as s;

            void graph()
            {
                s.seed();
                a.stepA();
                b.stepB();
            }
            """;

        CompiledShader compiled = Compile("Lab/diamond", root);
        Assert.That(compiled.Groups.Count(g => g.StackPath == "Lab/shared"), Is.EqualTo(1));
        StackGraph graph = StackGraph.Of(compiled).Authored();
        Assert.That(graph.Resources.Count(r => r.Name.EndsWith("sharedData", System.StringComparison.Ordinal)), Is.EqualTo(1));
    }

    [Test]
    public void CyclicDependency_ThrowsError()
    {
        StackDependencies.Resolver = path => path switch
        {
            "Lab/a" => [new StackFile("a.slang", "use singleton Lab/b as b;")],
            "Lab/b" => [new StackFile("b.slang", "use singleton Lab/a as a;")],
            _ => null,
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            StackDependencies.Lower("Lab/root", "use singleton Lab/a as a;", out _))!;
        Assert.That(error.Message, Does.Contain("cyclic stack dependency"));
    }

    [Test]
    public void MissingDependency_ThrowsError()
    {
        StackDependencies.Resolver = _ => null;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            StackDependencies.Lower("Lab/root", "use singleton Lab/nope as nope;", out _))!;
        Assert.That(error.Message, Does.Contain("was not found"));
    }
}
