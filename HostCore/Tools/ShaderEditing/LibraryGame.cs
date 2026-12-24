using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Games of nothing but the library's own kits, compiled as the IDE compiles a game it opens. The build does it
/// (<c>--bake</c>): what a kit's code compiles to is the same in every game that uses it (<see cref="Xanadu.Slang.Spine.SpineLink"/>),
/// so a game opened on a new machine has only its own code left to compile.
/// </summary>
public static class LibraryGame
{
    /// <summary>What a game calls of the kits it uses, in the order it would.</summary>
    private static readonly string[][] Games =
    [
        ["ui.ui2d.HandleInput", "ui.ui2d.Layout"],
        ["ui.ui2d.HandleInput", "ui.menu.HandleInput", "ui.field.HandleInput", "ui.number.HandleInput", "ui.field_menu.HandleInput", "ui.slider.HandleInput", "ui.dock.HandleInput",
            "ui.tree.HandleInput", "ui.lines.HandleInput", "ui.table.HandleInput", "ui.dock.Update", "ui.tree.Update", "ui.lines.Update", "ui.table.Update", "ui.number.Layout", "ui.ui2d.Layout"],
        ["engine.physics.Step", "engine.particles.Update", "engine.text.Layout"],
        ["engine.rich.rich.Update"],
    ];

    /// <summary>The kits a game calls in its <c>FixedStep</c>.</summary>
    private static readonly string[] Steps = ["engine.physics", "engine.particles"];

    /// <summary>Compiles them all; there is nothing to run.</summary>
    public static void Compile() => Parallel.For(0, Games.Length, i => SpineBuild.Plan($"library/{i}.xs", Source($"library_{i}", Games[i])));

    private static string Source(string module, string[] calls)
    {
        string[] kits = [.. calls.Select(Kit).Distinct()];
        IEnumerable<string> uses = kits.Select((kit, i) => $"using {kit} as kit{i};\n");
        string List(string name, bool steps) =>
            $"void {name}()\n{{\n{string.Concat(calls.Where(call => Steps.Contains(Kit(call)) == steps).Select(call => $"    kit{kits.IndexOf(Kit(call))}.{call[(Kit(call).Length + 1)..]}();\n"))}}}\n";
        return $"module {module};\n{string.Concat(uses)}\n{(kits.Any(Steps.Contains) ? List("FixedStep", steps: true) : "")}{List("Frame", steps: false)}";
    }

    private static string Kit(string call) => call[..call.LastIndexOf('.')];
}
