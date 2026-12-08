using System.Linq;
using NUnit.Framework;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang.Tests;

/// <summary>End-to-end compile tests for the XSlang compiler and lowering upgrades.</summary>
[TestFixture]
public sealed class XsUpgradesTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private static StackBuild Plan(string source) => Compile(source).Build!.Shape;

    // 1. Multi-branch merge in each fragment

    [Test]
    public void MultiBranchMergeIntoFrameAllowsEarlyExitsAndImplicitBlend()
    {
        const string source = """
            import xanadu;

            system draw once
            {
                raster item
                each fragment f
                {
                    if (f.uv.x < 0.2)
                        merge float4(0) into frame;
                    if (f.uv.x > 0.8)
                        merge float4(1, 0, 0, 1) into frame with blend add;
                    merge f.colour into frame with blend add;
                }
            }
            """;
        StackBuild plan = Plan(source);
        BuildPass draw = plan.Passes.Single(pass => pass.Name == "draw");
        Assert.That(draw.Blend, Is.EqualTo(BlendMode.Add));
        Assert.That(draw.Draw!.Value.Outputs, Has.Length.EqualTo(1));
    }

    [Test]
    public void MultiBranchMergeWithConflictingBlendsIsRefused()
    {
        const string source = """
            import xanadu;

            system draw once
            {
                raster item
                each fragment f
                {
                    if (f.uv.x < 0.5)
                        merge float4(1) into frame with blend add;
                    merge f.colour into frame with blend mix;
                }
            }
            """;
        Assert.That(() => Compile(source), Throws.InvalidOperationException.With.Message.Contains("same blend"));
    }

    [Test]
    public void MultiBranchMergeIntoSingleImageCompilesWithOneTarget()
    {
        const string source = """
            import xanadu;

            image float4 shown;

            system draw once
            {
                raster item
                each fragment f
                {
                    if (f.uv.x < 0.5)
                        merge float4(1, 0, 0, 1) into shown;
                    merge float4(0, 1, 0, 1) into shown;
                }
            }

            present(shown);
            """;
        StackBuild plan = Plan(source);
        BuildPass draw = plan.Passes.Single(pass => pass.Name == "draw");
        Assert.That(draw.Draw!.Value.Outputs.Select(o => (o.Field, o.Type)), Is.EqualTo(new[] { ("shown", "float4") }));
        BuildDraw step = plan.Schedule.OfType<BuildDraw>().Single(d => plan.Passes[d.Pass] == draw);
        Assert.That(step.Targets.Select(i => plan.Images[i].Name), Is.EqualTo(new[] { "shown" }));
    }

    [Test]
    public void MultiTargetMrtStillRefusesDuplicateTarget()
    {
        const string source = """
            import xanadu;

            image float4 a;
            image float4 b;

            system draw once
            {
                raster item
                each fragment f
                {
                    merge float4(1) into a;
                    merge float4(1) into b;
                    merge float4(0) into a;
                }
            }

            present(a);
            """;
        Assert.That(() => Compile(source), Throws.InvalidOperationException.With.Message.Contains("merges into a twice"));
    }

    // 2 & 3. raster quad of fn, raster item, and optional ItemInput in each fragment

    [Test]
    public void RasterQuadAndRasterItemWithShorthandFragmentCompile()
    {
        const string source = """
            import xanadu;

            system moved once
            {
                ItemVertex corner(uint k) { return item.corner(k); }
                raster quad of corner
                each fragment i
                {
                    merge float4(i.uv, 0, 1) into frame;
                }
            }

            system plain once
            {
                raster item
                each fragment f
                {
                    merge float4(0, f.uv, 1) into frame with blend add;
                }
            }
            """;
        StackBuild plan = Plan(source);
        Assert.That(plan.Passes.Select(pass => pass.Name), Is.EqualTo(new[] { "moved", "plain" }));
        Assert.That(plan.Passes[0].Draw!.Value.Across, Is.EqualTo(1));
        Assert.That(plan.Passes[1].Draw!.Value.Down, Is.EqualTo(1));
    }

    // 4. Optional cell c / row r in launch

    [Test]
    public void MeshLaunchWithoutCellOrRowCompiles()
    {
        const string gridSource = """
            import xanadu;

            system star launch grid(2, 2) count 1 each meshlet m (mesh.Star<5>)
            {
                m = m.shaped(mesh.Star<5>(10, 0.4));
                raster m
                each fragment f
                {
                    merge f.colour into frame;
                }
            }
            """;
        BuildPass star = Plan(gridSource).Passes.Single();
        Assert.That(star.Mesh!.Value.Task, Is.EqualTo("star_count"));
        Assert.That(star.Copies, Is.Not.Null);

        const string rowSource = """
            import xanadu;

            list uint items[4];
            system seed once { items[0] = 1; }
            system drawn launch in items each meshlet m (mesh.Star<5>)
            {
                m = m.shaped(mesh.Star<5>(10 + copy, 0.4));
                raster m
                each fragment f
                {
                    merge f.colour into frame;
                }
            }
            """;
        StackBuild rowPlan = Plan(rowSource);
        BuildPass drawn = rowPlan.Passes.Single(pass => pass.Name == "drawn");
        Assert.That(drawn.CopiesBuffer, Is.GreaterThanOrEqualTo(0));
        Assert.That(rowPlan.Buffers[drawn.CopiesBuffer].Name, Is.EqualTo("items"));
    }

    // 5. after on top-level UseItem

    [Test]
    public void BlockUseAfterOrdersAfterNamedSystem()
    {
        const string source = """
            import xanadu;

            block Field field[64, 32];
            [Default(1)] uniform float fade;
            [Default(0.4)] uniform float amount;

            field.spread(fade, amount) after pour when fade > 0;

            system pour each i < 64 * 32 out field
            {
                field.deposit(float2(i % 64, i / 64) / float2(64, 32), 0.1);
            }

            float4 shade(ItemInput i) { return float4(field.shown(i.uv), 0, 0, 1); }
            """;
        StackBuild plan = Plan(source);
        Assert.That(plan.Order, Is.EqualTo(new[] { "pour", "field_spread" }));
        Assert.That(plan.Schedule[0], Is.TypeOf<BuildCall>());
        Assert.That(plan.Schedule[1], Is.TypeOf<BuildBranch>());
    }

    [Test]
    public void BlockUseAfterUnknownSystemReportsFileError()
    {
        const string source = """
            import xanadu;

            block Field field[64, 32];
            field.spread(1, 0.4) after missing;
            float4 shade(ItemInput i) { return float4(field.shown(i.uv), 0, 0, 1); }
            """;
        Assert.That(() => Compile(source), Throws.InvalidOperationException.With.Message.Contains("missing"));
    }

    // 6. Scoped when cond { ... } [else { ... }] blocks

    [Test]
    public void ScopedWhenBlocksBranchSystemsAndPresents()
    {
        const string source = """
            import xanadu;

            [Default(0)] uniform int mode;
            image float4 a;
            image float4 b;

            when mode == 0
            {
                system paintA each pixel px in a { px.value = float4(1, 0, 0, 1); }
                present(a);
            }
            else
            {
                system paintB each pixel px in b { px.value = float4(0, 1, 0, 1); }
                present(b);
            }
            """;
        StackBuild plan = Plan(source);
        string[] Eval(int mode)
        {
            var runs = new System.Collections.Generic.List<StackBuild.Run>();
            plan.Walk(name => name == "mode" ? BuildValue.Of(mode) : null, runs);
            return [.. runs.Select(run => plan.Passes[run.Pass].Name)];
        }

        Assert.That(Eval(0), Is.EqualTo(new[] { "paintA", "present_a" }));
        Assert.That(Eval(1), Is.EqualTo(new[] { "paintB", "present_b" }));
    }

    // 7. Scalar [Screen(w, h)] inbox Screen view;

    [Test]
    public void ScreenInboxIsScalarStoredAndPlainInboxRemainsHostSized()
    {
        const string source = """
            import xanadu;
            import ui.screen;

            [Screen(960, 540)] inbox Screen view;
            inbox uint other;
            image float4 mid;
            image float4 shown;

            // Written before fill so XsAccess.Reordered runs StackLowering again.
            system paint each pixel px in shown
            {
                float2 p = view.inside(px.screenPixel);
                px.value = mid[px.at] + float4(p / max(view.size, 1), float(other[0]), 1);
            }

            system fill each pixel px in mid
            {
                px.value = float4(view.scale, 0, 0, 1);
            }

            present(shown);
            """;
        CompiledShader compiled = Compile(source);
        StackBuild plan = compiled.Build!.Shape;
        BuildBuffer view = plan.Buffers.Single(buffer => buffer.Name == "view");
        BuildBuffer other = plan.Buffers.Single(buffer => buffer.Name == "other");
        Assert.That((view.Count, view.Host, view.Stored, view.HostSized), Is.EqualTo((1L, true, true, false)));
        Assert.That((other.Count, other.Host, other.Stored, other.HostSized), Is.EqualTo((0L, true, false, true)));
        Assert.That(plan.Order, Is.EqualTo(new[] { "fill", "paint" }));
    }
}
