using System.Globalization;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The source of what the UI section adds (<c>ide.design</c>'s Add buttons, by their numbers), and of the components it
/// writes on a widget. <paramref name="ui"/> and <paramref name="theme"/> are what the file calls <c>ui.ui2d</c>'s and
/// <c>ui.theme</c>'s names by (<see cref="SceneEdit.Prefix"/>).
/// </summary>
internal sealed class DesignPalette(string ui, string theme)
{
    private const int Column = 0, Row = 1, Button = 2;

    /// <summary>Containers inside each other take turns, so each stands out from the one it is in.</summary>
    private static readonly string[] Backgrounds = ["ThemeRaised", "ThemeInset", "ThemeButton"];

    /// <summary>What number <paramref name="what"/> is called.</summary>
    public static string NameOf(uint what) => what switch { Column => "Column", Row => "Row", Button => "Button", _ => "Label" };

    /// <summary>A new widget, <paramref name="depth"/> containers down; at a scene's top a container starts big enough to work in.</summary>
    public string Widget(uint what, int depth)
    {
        string name = NameOf(what), size = depth == 0 ? "float2(640, 400)" : what == Row ? "float2(240, 72)" : "float2(240, 120)";
        string body = what switch
        {
            Column or Row => $"""
                    {ui}Box(minSize: {size}, padding: 16);
                    {ui}Stack(direction: {ui}{(what == Row ? "Horizontal" : "Vertical")}, gap: 12, align: {ui}Stretch);
                    {ui}Style(background: {theme}{Backgrounds[depth % Backgrounds.Length]}, textColour: {theme}ThemeText, cornerRadius: 6);
                """,
            Button => $"""
                    {ui}Box(minSize: float2(160, 44), padding: 12);
                    {ui}buttonText("Button", 18);
                """,
            _ => $"""
                    {ui}buttonText("Label", 18);
                """,
        };
        return $"{ui}{name} {{\n{body.ReplaceLineEndings("\n")}\n}}";
    }

    public string Position(Vector2 at) => $"{ui}Position({Float2(at)})";

    public string Box(Vector2 size, Vector2 padding) =>
        $"{ui}Box(minSize: {Float2(size)}, padding: {(padding.X == padding.Y ? SceneEdit.Written(padding.X) : Float2(padding))})";

    private static string Float2(Vector2 v) => string.Create(CultureInfo.InvariantCulture, $"float2({SceneEdit.Written(v.X)}, {SceneEdit.Written(v.Y)})");
}
