using System.Text;

namespace XSlang.Frames;

/// <summary>
/// The widgets a scene's editor adds, by number: what each is in a scene's source, and the function that spawns it in a
/// running world, both made from one list, so a widget added live is the one its source says. An editor's builds hold the
/// function (<see cref="Source"/>); a game's don't.
/// </summary>
public static class ScenePalette
{
    /// <summary>The module of the function that spawns a widget, and the function: <c>Entity Spawner(uint entry)</c>.</summary>
    public const string Module = "ide.palette", Spawner = "scenePaletteWidget";

    public const uint Column = 0, Row = 1, Button = 2, Label = 3;

    private const uint Whats = 4, Depths = 4;

    /// <summary>Containers inside each other take turns, so each stands out from the one it is in.</summary>
    private static readonly string[] Backgrounds = ["ThemeRaised", "ThemeInset", "ThemeButton"];

    /// <summary>The widget <paramref name="what"/> is <paramref name="depth"/> containers down: at a scene's top a container starts big enough to work in.</summary>
    public static uint EntryOf(uint what, int depth)
    {
        what = Math.Min(what, Label);
        return what > Row || depth == 0 ? what : what + Whats * (uint)(1 + depth % Backgrounds.Length);
    }

    public static string NameOf(uint entry) => (entry % Whats) switch { Column => "Column", Row => "Row", Button => "Button", _ => "Label" };

    /// <summary>Its source, on lines from no indent. <paramref name="ui"/> and <paramref name="theme"/> are what the file calls <c>ui.ui2d</c>'s and <c>ui.theme</c>'s names by.</summary>
    public static string Widget(uint entry, string ui, string theme) =>
        $"{ui}{NameOf(entry)} {{\n{string.Concat(Members(entry, ui, theme).Select(m => $"    {m};\n"))}}}";

    /// <summary>The module that spawns them.</summary>
    public static string Source
    {
        get
        {
            var made = new StringBuilder($"module {Module};\nusing ui.ui2d as ui;\nusing ui.theme as theme;\n\npublic Entity {Spawner}(uint entry)\n{{\n    Entity made = ENTITY_NONE;\n");
            for (uint entry = 0; entry < Whats * Depths; entry++)
                if (entry < Whats || entry % Whats <= Row)
                    made.Append($"    if (entry == {entry}) made = cmd.Spawn({string.Join(", ", Members(entry, "ui.", "theme.").Prepend("ui." + NameOf(entry)))});\n");
            return made.Append("    return made;\n}\n").ToString();
        }
    }

    private static string[] Members(uint entry, string ui, string theme)
    {
        uint what = entry % Whats, depth = entry / Whats;
        string size = depth == 0 ? "float2(640, 400)" : what == Row ? "float2(240, 72)" : "float2(240, 120)";
        return what switch
        {
            Column or Row =>
            [
                $"{ui}Box(minSize: {size}, padding: 16)",
                $"{ui}Stack(direction: {ui}{(what == Row ? "Horizontal" : "Vertical")}, gap: 12, align: {ui}Stretch)",
                $"{ui}Style(background: {theme}{Backgrounds[depth == 0 ? 0 : depth - 1]}, textColour: {theme}ThemeText, cornerRadius: 6)",
            ],
            Button => [$"{ui}Box(minSize: float2(160, 44), padding: 12)", $"{ui}buttonText(\"Button\", 18)"],
            _ => [$"{ui}buttonText(\"Label\", 18)"],
        };
    }
}
