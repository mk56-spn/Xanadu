using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Games of nothing but the library's own kits, compiled as the IDE compiles a game it opens. The engine's build does it
/// (<c>--bake</c>), and has the driver build them: an engine program is the same in every game
/// (<see cref="Xanadu.Slang.Spine.SpineTables"/>), so a game opened later has only its own code left to compile.
/// </summary>
public static class LibraryGame
{
    /// <summary>
    /// What a game calls of the kits it uses, in the order it would. The kits' looks come with them; what draw prep holds
    /// of the engine's meshes goes by which mesh kits a game has, so each set of those is a game here. They hear every event
    /// of their kits', for the programs that put its rows in order. The one with the widgets has a scene of them: the step
    /// that edits a running world spawns the UI section's palette in a game that has one (<see cref="SpineBuild.Plan"/>).
    /// </summary>
    private static readonly string[][] Games =
    [
        ["ui.ui2d.HandleInput", "ui.menu.HandleInput", "ui.field.HandleInput", "ui.number.HandleInput", "ui.field_menu.HandleInput", "ui.slider.HandleInput", "ui.controls.HandleInput", "ui.dock.HandleInput",
            "ui.tree.HandleInput", "ui.lines.HandleInput", "ui.table.HandleInput", "ui.side_popup.HandleInput", "ui.document.HandleInput",
            "ui.dock.Update", "ui.tree.Update", "ui.lines.Update", "ui.table.Update", "ui.document.Update", "ui.setting_rows.UpdateValues",
            "ui.aero.Dress", "ui.number.Layout", "ui.words.Layout", "ui.ui2d.Layout", "ui.words.Sync"],
        ["engine.touch.FindTouches", "engine.physics.Step", "engine.particles.Update", "engine.rich.rich.Update", "engine.rich.edit.Update", "engine.text.Layout"],
        ["engine.mesh.CutShapes", "engine.view.FindViews"],
        ["render.scene.LightScene", "render.shapes.ListShapes"],
    ];

    /// <summary>The kits a game calls in its <c>FixedStep</c>.</summary>
    private static readonly string[] Steps = ["engine.physics", "engine.particles"];

    /// <summary>The plans of them all, and of one that hears the events an entity at a time, which orders their rows otherwise; there is nothing to run.</summary>
    public static SpinePlan[] Compile() =>
    [
        .. Games.Select(calls => (Kits: Kits(calls), Calls: calls, Each: false)).Append((Kits([.. Games.SelectMany(calls => calls)]), [], true))
            .AsParallel().AsOrdered().Select((game, i) => SpineBuild.Plan($"library/{i}.xs", Source($"library_{i}", game.Kits, game.Calls, game.Each))),
    ];

    private static string Source(string module, string[] kits, string[] calls, bool each)
    {
        IEnumerable<string> uses = kits.Select((kit, i) => $"using {kit} as kit{i};\n");
        (string Step, string Code)[] hears = [.. kits.SelectMany((kit, i) => Events(kit).Select(name => ($"Hear{name}", each
            ? $"(ref Hears hears, kit{i}.{name}[] heard) {{ hears.any += heard.count; }}"
            : $"(kit{i}.{name} heard) {{ Heard.any = 1u; }}")))];
        IEnumerable<string> Called(bool steps) => calls.Where(call => Steps.Contains(Kit(call)) == steps).Select(call => $"kit{kits.IndexOf(Kit(call))}.{call[(Kit(call).Length + 1)..]}");
        string List(string name, IEnumerable<string> steps) => $"void {name}()\n{{\n{string.Concat(steps.Select(step => $"    {step}();\n"))}}}\n";
        int widgets = calls.Length > 0 ? kits.IndexOf("ui.ui2d") : -1;
        string scene = widgets < 0 ? "" : $"scene Screen {{ kit{widgets}.Column Board {{ }} }}\nvoid Start() {{ Screen(); }}\n";
        return $$"""
            module {{module}};
            {{string.Concat(uses)}}
            singleton Heard { uint any; }
            component Hears { uint any; }
            {{scene}}{{string.Concat(hears.Select(hear => $"void {hear.Step}{hear.Code}\n"))}}
            {{(kits.Any(Steps.Contains) ? List("FixedStep", Called(true)) : "")}}{{List("Frame", Called(false).Concat(hears.Select(hear => hear.Step)))}}
            """;
    }

    private static string[] Kits(string[] calls) => [.. calls.Select(Kit).Distinct()];

    private static IEnumerable<string> Events(string kit) =>
        PublicEvent.Matches(SpineSources.Read(Path.Combine(SpineSources.Root, kit.Replace('.', '/') + ".xs")) ?? "").Select(found => found.Groups[1].Value);

    private static readonly Regex PublicEvent = new(@"^public event (\w+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static string Kit(string call) => call[..call.LastIndexOf('.')];
}
