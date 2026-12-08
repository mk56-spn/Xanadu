using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Generic library default systems: multi-block/inbox/image schedules, block-owned images and reported buffers,
/// and library-shipped draws, mesh draws and pixel passes, exercised via <c>ui.kit</c> and <c>ui.kit3d</c>.
/// </summary>
[TestFixture]
public sealed class XsDefaultSystemsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledBuild Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("build.xs", source)])).Build!;

    private const string Ui2DDefaults = """
        import xanadu;
        import ui;
        import ui.kit;

        const uint NextBtn = 1, ResetBtn = 2, Compact = 3, Borders = 4, Roundness = 5, Swatch0 = 6;

        [Screen(960, 540)] inbox Screen view;
        block Ui ui[24];
        resource uint pickedSwatch;

        system build once
        {
            uint swatch = pickedSwatch;
            colour accent = colours.oklch(0.74, 0.18, float(swatch) / 6.0);
            bool compact = ui.toggled(Compact, false);
            bool borders = ui.toggled(Borders, true);
            float radius = ui.value(Roundness, 0.45);
            float pad = compact ? 8 : 18;
            float gap = compact ? 6 : 12;

            ui.begin(accent, colour(0.08, 0.09, 0.12), borders);
            uint root = ui.panel(view.rect.centre, float2(820, 440), pad, gap);

            uint header = ui.row(root, 50, 8, 8, true);
            ui.label(header, text("TREE HIT TESTING"), 34, 1, 16);
            if (ui.button(header, NextBtn, text("NEXT"), 96, 34, accent))
                pickedSwatch = (swatch + 1) % 6;
            if (ui.button(header, ResetBtn, text("RESET"), 96, 34))
            {
                pickedSwatch = 2;
                ui.reset();
            }

            uint body = ui.flexRow(root, 1, 0, gap);
            uint side = ui.column(body, 226, 12, gap);
            ui.toggle(side, Compact, text("COMPACT"), false);
            ui.toggle(side, Borders, text("BORDERS"), true);
            ui.slider(side, Roundness, text("ROUNDNESS"), 0.45);

            uint swatches = ui.grid(body, 3, 1, pad, gap);
            for (uint s = 0; s < 6; s++)
                if (ui.swatch(swatches, Swatch0 + s, colours.oklch(0.66, 0.18, float(s) / 6.0), s == swatch, 4 + radius * 36))
                    pickedSwatch = s;

            ui.label(root, text("PICKED SWATCH ").appended(swatch + 1), 36, 0, 14, accent);
            ui.end();
        }

        ui.run(view) after build;
        """;

    [Test]
    public void Ui2DDefaultsCompileAndWalk()
    {
        CompiledBuild compiled = Compile(Ui2DDefaults);
        Assert.That(compiled.Shape.Bundles.Any(b => b.Name == "world"), Is.True);
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.worldResolve"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.prepAll"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.walkAll"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.syncLaid"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.interactStep"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.drawBackdrop"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("ui.drawPanels"));
        Assert.That(compiled.Passes.Count(p => p.Drawn is not null), Is.EqualTo(2));
    }

    private const string Ui2DWithCustomSlot = """
        import xanadu;
        import ui;
        import ui.kit;

        const uint Speed = 1, PreviewSlot = 2;

        [Screen(960, 540)] inbox Screen view;
        block Ui ui[16];
        resource uint previewRow;

        system build once
        {
            colour accent = colours.oklch(0.75, 0.18, 0.62);
            ui.begin(accent);
            uint root = ui.panel(view.rect.centre, float2(600, 360));
            ui.label(root, text("CUSTOM SLOT"), 40);
            ui.slider(root, Speed, text("SPEED"), 0.5);
            previewRow = ui.slot(root, 160, 1);
            ui.end();
        }

        ui.layout() after build;
        ui.interact(view) after ui_layout;
        ui.draw(view);

        system preview after ui_draw once
        {
            ItemVertex corner(uint n)
            {
                ItemVertex v = item.corner(n);
                return view.placed(v, ui.corner(previewRow, v.uv), ui.size(previewRow));
            }
            raster quad of corner
            each fragment i
            {
                float spin = time * (0.6 + ui.value(Speed, 0.5) * 3.0);
                colour c = colours.oklch(0.75, 0.18, 0.62);
                merge c.withAlpha(Polygon(5, 42).rotated(spin).filled(i.local, view.aa)) into frame with blend mix;
            }
        }
        """;

    [Test]
    public void Composable2DDefaultsAllowCustomOverlaySystem()
    {
        CompiledBuild compiled = Compile(Ui2DWithCustomSlot);
        string[] order = compiled.Shape.Order;
        Assert.That(System.Array.IndexOf(order, "ui_layout"), Is.GreaterThan(System.Array.IndexOf(order, "build")));
        Assert.That(System.Array.IndexOf(order, "ui_interact"), Is.GreaterThan(System.Array.IndexOf(order, "ui_layout")));
        Assert.That(System.Array.IndexOf(order, "ui_draw"), Is.GreaterThan(System.Array.IndexOf(order, "ui_interact")));
        Assert.That(System.Array.IndexOf(order, "preview"), Is.GreaterThan(System.Array.IndexOf(order, "ui_draw")));
    }

    private const string Ui3DDefaults = """
        import xanadu;
        import ui;
        import ui.kit;
        import ui.kit3d;

        const uint Btn1 = 1, Btn2 = 2, Tog1 = 3, Tog2 = 4, HueSlider = 5, GlowSlider = 6;

        [Default(10)] uniform float rise;

        [Screen(1920, 1080)] inbox Screen view;
        block Ui ui[16];
        block WalkRig rig;
        block SpatialUi stage[1];

        system build once
        {
            float hue = ui.value(HueSlider, 0.14);
            colour accent = colours.oklch(0.75, 0.18, hue);

            ui.begin(accent);
            uint root = ui.panel(float2(0), float2(500, 320), 16, 12);
            ui.label(root, text("CLICK AND DRAG IN 3D"), 46, 0, 18, accent);

            uint body = ui.flexRow(root, 1, 0, 12);
            uint left = ui.flexColumn(body, 1, 12, 10);
            uint right = ui.flexColumn(body, 1, 12, 10);

            ui.button(left, Btn1, text("PRESSES ").appended(ui.clicks(Btn1)), 180, 48, colour(0, 0, 0, 0), 1);
            ui.button(left, Btn2, text("PRESSES ").appended(ui.clicks(Btn2)), 180, 48, colour(0, 0, 0, 0), 1);
            ui.toggle(left, Tog1, text("TOGGLE 1"), false, 48, 1);

            ui.toggle(right, Tog2, text("TOGGLE 2"), true, 48, 1);
            ui.slider(right, HueSlider, text("HUE"), 0.14, 48, 1);
            ui.slider(right, GlowSlider, text("GLOW"), 0.65, 48, 1);
            ui.end();

            stage.upright(0, root, float3(0, 0, 520), float3(0, 0, -1), 1.0, rise);
        }

        stage.run(rig, ui, view) after build;
        """;

    [Test]
    public void Ui3DDefaultsCompileOwnImagesAndReportedHold()
    {
        CompiledBuild compiled = Compile(Ui3DDefaults);
        StackBuild plan = compiled.Shape;
        Assert.That(plan.Buffers.Any(b => b.Type == "PointerHold" && b.Reported), Is.True);
        Assert.That(plan.Images.Select(i => i.Name), Is.SupersetOf(new[] { "stage_colour", "stage_world", "stage_depth", "stage_shown" }));
        Assert.That(compiled.Passes.Any(p => p.Drawn is { Mesh: true }), Is.True);
        Assert.That(compiled.Passes.Any(p => p.Tile is not null), Is.True);
    }

    private const string Ui3DWithCustomCompositor = """
        import xanadu;
        import ui;
        import ui.kit;
        import ui.kit3d;

        const uint Btn1 = 1;

        [Screen(1920, 1080)] inbox Screen view;
        block Ui ui[8];
        block WalkRig rig;
        block SpatialUi stage[1];
        image float4 customOut;

        system build once
        {
            ui.begin(colours.oklch(0.75, 0.18, 0.55));
            uint root = ui.panel(float2(0), float2(420, 220));
            ui.label(root, text("CUSTOM WORLD"), 44);
            ui.button(root, Btn1, text("PRESS"), 180, 48);
            ui.end();
            stage.upright(0, root, float3(0, 0, 480), float3(0, 0, -1));
        }

        ui.layout() after build;
        rig.walk();
        rig.pick(view, stage, ui) after ui_layout, rig_walk;
        stage.draw(rig, ui) after rig_pick;

        system customCompose after stage_draw each pixel px in customOut
        {
            float4 panel = stage.colour[px.at];
            float4 seen = stage.world[px.at];
            colour bg = colour(0.06, 0.04, 0.12);
            px.value = seen.w > 0.5 ? bg.tinted(colour(panel.rgb), saturate(panel.a)) : bg;
        }

        present(customOut);
        """;

    [Test]
    public void Composable3DDefaultsAllowCustomWorldCompositor()
    {
        CompiledBuild compiled = Compile(Ui3DWithCustomCompositor);
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("customCompose"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("present_customOut"));
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Not.Contain("stage.composePixels"));
    }

    private const string UserEcsOnUiEntities = """
        import xanadu;
        import ui;
        import ui.kit;

        const uint PlayBtn = 1;

        component Glow
        {
            float heat;
        }

        [Screen(960, 540)] inbox Screen view;
        block Ui ui[8];
        query hoveredUi = entity with UiLaid, UiHovered max 8;

        system build once
        {
            ui.begin(colours.oklch(0.75, 0.18, 0.55));
            uint root = ui.panel(view.rect.centre, float2(420, 180));
            ui.button(root, PlayBtn, text("PLAY"), 180, 48);
            Entity e = ui.entity(1);
            if (!(e is none))
                add Glow(0.5) to e;
            ui.end();
        }

        system heatHovered of Sim each entity e (in UiLaid box, inout Glow g) with UiHovered
        {
            g.heat = min(g.heat + dt * 4.0 + box.size.x * 0.0, 1.0);
        }

        ui.run(view) after build;
        """;

    [Test]
    public void UserEcsSystemsOperateDirectlyOnUiEntities()
    {
        CompiledBuild compiled = Compile(UserEcsOnUiEntities);
        Assert.That(compiled.Shape.Bundles.Any(b => b.Name == "world"), Is.True);
        Assert.That(compiled.Shape.Bundles.Any(b => b.Name == "hoveredUi"), Is.True);
        Assert.That(compiled.Passes.Select(p => p.Name), Does.Contain("heatHovered"));
    }

    private const string CustomFragmentOnOne2DButton = """
        import xanadu;
        import ui;
        import ui.kit;

        const uint PlayBtn = 1;

        [Screen(960, 540)] inbox Screen view;
        block Ui ui[8];

        system build once
        {
            ui.begin(colours.oklch(0.75, 0.18, 0.55));
            uint root = ui.panel(view.rect.centre, float2(420, 180));
            ui.customButton(root, PlayBtn, 220, 56);
            ui.end();
        }

        ui.run(view) after build;

        system playButtonLook after ui_run once
        {
            ItemVertex corner(uint k) => ui.quad(view, item.corner(k), PlayBtn);
            raster quad of corner

            each fragment i
            {
                float2 size = ui.sizeOf(PlayBtn);
                bool hov = ui.hovered(PlayBtn);
                bool held = ui.pressed(PlayBtn);
                colour c = colours.oklch(held ? 0.62 : hov ? 0.82 : 0.72, 0.22, frac(i.local.x / 200 + time * 0.4));
                merge c.withAlpha(Box(size, 12).filled(i.local, view.aa)) into frame with blend mix;
            }
        }
        """;

    private const string CustomFragmentOnOne3DButton = """
        import xanadu;
        import ui;
        import ui.kit;
        import ui.kit3d;

        const uint PlayBtn = 1;

        [Screen(1920, 1080)] inbox Screen view;
        block Ui ui[8];
        block WalkRig rig;
        block SpatialUi stage[1];

        system build once
        {
            ui.begin(colours.oklch(0.75, 0.18, 0.55));
            uint root = ui.panel(float2(0), float2(420, 180));
            ui.customButton(root, PlayBtn, 220, 56);
            ui.end();
            stage.upright(0, root, float3(0, 0, 520), float3(0, 0, -1), 1.0, 10.0);
        }

        ui.layout() after build;
        rig.walk() after build;
        rig.pick(view, stage, ui) after ui_layout, rig_walk;
        stage.draw(rig, ui) after rig_pick;

        system playButtonLook after stage_draw each meshlet m (4 corners, 2 triangles) in stage.depth
        {
            m = stage.quad(m, rig, ui, PlayBtn, boxSize);
            raster m

            each fragment i
            {
                float2 size = ui.sizeOf(PlayBtn);
                bool hov = ui.hovered(PlayBtn);
                colour c = colours.oklch(hov ? 0.85 : 0.72, 0.22, frac(i.local.x / 200 + time * 0.4));
                merge c.withAlpha(Box(size, 12).filled(i.local, quadAa(i.local))) into stage.colour with blend mix;
            }
        }

        stage.compose(rig, view) after playButtonLook;
        """;

    [Test]
    public void CustomFragmentOnOne2DButtonCompiles()
    {
        CompiledBuild compiled = Compile(CustomFragmentOnOne2DButton);
        Assert.That(compiled.Passes.Any(p => p.Name == "playButtonLook" && p.Drawn is not null), Is.True);
    }

    [Test]
    public void CustomFragmentOnOne3DButtonCompiles()
    {
        CompiledBuild compiled = Compile(CustomFragmentOnOne3DButton);
        Assert.That(compiled.Passes.Any(p => p.Name == "playButtonLook" && p.Drawn is { Mesh: true }), Is.True);
    }
}
