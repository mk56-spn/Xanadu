using System.Text;

namespace XSlang.Frames;

/// <summary>
/// The widgets a scene's editor adds, by number: what each is in a scene's source, and the function that spawns it in a
/// running world, both made from one list, so a widget added live is the one its source says. An editor's builds hold the
/// function (<see cref="Source"/>); a game's don't. A widget with others in it is added as several, one entry each.
/// </summary>
public static class ScenePalette
{
    /// <summary>The module of the function that spawns a widget, and the function: <c>Entity Spawner(uint entry)</c>.</summary>
    public const string Module = "ide.palette", Spawner = "scenePaletteWidget";

    /// <summary>The first of <c>ide.design</c>'s buttons, which name them in this order.</summary>
    public const uint Column = 0, Row = 1, Label = 8, Button = 9, Dropdown = 17, Dialog = 22;

    /// <param name="Members">Its components and tags, in the names <see cref="SceneKits"/> has for the modules.</param>
    /// <param name="Shaded">A container that stands out from the one it is in, and at a scene's top starts big enough to work in.</param>
    private sealed record Widget(string Name, string Prefab, string[] Members, bool Shaded = false)
    {
        public Widget[] Parts { get; init; } = [];
    }

    private const string Size = "$size", Shade = "$shade";
    private const string Shaded = $"ui.Style(background: theme.{Shade}, textColour: theme.ThemeText, cornerRadius: 6)";

    private static readonly Widget[] Tops =
    [
        new("Column", "ui.Column", [$"ui.Box(minSize: {Size}, padding: 16)", "ui.Stack(direction: ui.Vertical, gap: 12, align: ui.Stretch)", Shaded], Shaded: true),
        new("Row", "ui.Row", [$"ui.Box(minSize: {Size}, padding: 16)", "ui.Stack(direction: ui.Horizontal, gap: 12, align: ui.Stretch)", Shaded], Shaded: true),
        new("Grid", "ui.Column", [$"ui.Box(minSize: {Size}, padding: 16)", "ui.Stack(direction: ui.Vertical, gap: 12, align: ui.Stretch, columns: 3)", Shaded], Shaded: true),
        new("Scroll", "ui.Column", [$"ui.Box(minSize: {Size}, padding: 16)", "ui.Stack(direction: ui.Vertical, gap: 8, align: ui.Stretch)", Shaded, "ui.Scroll"], Shaded: true),
        new("Card", "controls.Card", ["ui.Box(minSize: float2(320, 160), padding: 16)"]),
        new("Spacer", "controls.Spacer", []),
        new("Divider", "controls.Divider", []),
        new("Heading", "ui.Label", ["text.makeText(\"Heading\", 32, text.TextLeft, text.SansSemibold)"]),
        new("Label", "ui.Label", ["text.makeText(\"Label\", 18)"]),
        Pressed("Button", "Button"),
        Primary("Primary button", "Continue"),
        new("Checkbox", "controls.CheckBox", ["text.makeText(\"Checkbox\", 16)"]),
        new("Radio button", "controls.RadioButton", ["text.makeText(\"Choice\", 16)"]),
        Switch(),
        new("Slider", "slider.SliderBar", ["ui.Box(minSize: float2(200, 24))", "slider.Slider(value: 0.5, minimum: 0, maximum: 1)"]),
        new("Text field", "fields.TextField", ["ui.Box(minSize: float2(240, 32), padding: 10)"])
        {
            Parts = [new("Placeholder", "fields.Placeholder", ["ui.Box(minSize: float2(0, 0), padding: 10)", "text.makeText(\"Type here\", 14)"])],
        },
        new("Number field", "numbers.NumberField", ["ui.Box(minSize: float2(100, 32), padding: 10)", "numbers.Number(value: 0, step: 1, minimum: 0, maximum: 100, decimals: 0)", "text.makeText(\"0\", 14)"]),
        new("Dropdown", "menu.Dropdown", ["ui.Box(minSize: float2(180, 32), padding: 10)", "text.makeText(\"Choose\", 14)"])
        {
            Parts = [new("Menu", "menu.Menu", []) { Parts = [Choice(1, "First"), Choice(2, "Second"), Choice(3, "Third")] }],
        },
        new("Progress bar", "controls.ProgressBar", ["ui.Box(minSize: float2(200, 8))", "controls.Progress(value: 0.6)"]),
        new("Icon", "icons.IconView", ["ui.Box(minSize: float2(32, 32))", "icons.Icon(shape: icons.Shape.Star, size: 32, colour: theme.ThemeText, stroke: 2)"]),
        new("Tabs", "ui.Row", ["ui.Stack(direction: ui.Horizontal, gap: 4, align: ui.Stretch)"]) { Parts = [Tab("First", "ui.Selected"), Tab("Second"), Tab("Third")] },
        new("Setting", "ui.Row", ["ui.Box(minSize: float2(320, 40), padding: 0)", "ui.Stack(direction: ui.Horizontal, gap: 12, align: 0.5)"])
        {
            Parts = [new("Label", "ui.Label", ["ui.Grow(weight: 1)", "text.makeText(\"Setting\", 16)"]), Switch()],
        },
        new("Dialog", "controls.Card", ["ui.Box(minSize: float2(420, 0), padding: 24)", "ui.Stack(direction: ui.Vertical, gap: 16, align: ui.Stretch)"])
        {
            Parts =
            [
                new("Heading", "ui.Label", ["text.makeText(\"Are you sure?\", 24, text.TextLeft, text.SansSemibold)"]),
                new("Label", "ui.Label", ["text.makeText(\"This can't be undone.\", 16)"]),
                new("Row", "ui.Row", ["ui.Stack(direction: ui.Horizontal, gap: 8, align: ui.Stretch, justify: 1)"]) { Parts = [Pressed("Button", "Cancel"), Primary("Button", "OK")] },
            ],
        },
    ];

    /// <summary>Every widget and every part of one, those that can be asked for first; an entry is a place here, and how deep it goes.</summary>
    private static readonly Widget[] All = [.. Tops, .. Tops.SelectMany(PartsOf)];

    private static readonly uint Whats = (uint)All.Length;

    /// <summary>Containers inside each other take turns, so each stands out from the one it is in.</summary>
    private static readonly string[] Backgrounds = ["ThemeRaised", "ThemeInset", "ThemeButton"];

    /// <summary>
    /// What adding widget <paramref name="what"/> puts in, <paramref name="depth"/> containers down: an entry each, the widget
    /// first, and the place here of the one it goes into (-1 for the widget itself).
    /// </summary>
    public static IReadOnlyList<(uint Entry, int Into)> Parts(uint what, int depth)
    {
        var made = new List<(uint, int)>();
        Put(Tops[(int)Math.Min(what, (uint)Tops.Length - 1)], -1);
        return made;

        void Put(Widget widget, int into)
        {
            int at = made.Count;
            made.Add((EntryOf(widget, depth), into));
            foreach (Widget part in widget.Parts)
                Put(part, at);
        }
    }

    /// <summary>The widget <paramref name="what"/> alone, <paramref name="depth"/> containers down.</summary>
    public static uint EntryOf(uint what, int depth) => EntryOf(Tops[(int)Math.Min(what, (uint)Tops.Length - 1)], depth);

    private static uint EntryOf(Widget widget, int depth)
    {
        uint place = (uint)Array.FindIndex(All, w => ReferenceEquals(w, widget));
        return !widget.Shaded || depth == 0 ? place : place + Whats * (uint)(1 + depth % Backgrounds.Length);
    }

    public static string NameOf(uint entry) => All[entry % Whats].Name;

    /// <summary>The modules it is made of (<see cref="SceneKits.Use"/>).</summary>
    internal static IEnumerable<string> KitsOf(uint entry) => SceneKits.In($"{All[entry % Whats].Prefab} {string.Join(' ', Members(entry))}");

    /// <summary>Its source, on lines from no indent, in the names a file has for the modules.</summary>
    public static string WidgetOf(uint entry, SceneNames names)
    {
        string body = string.Concat(Members(entry).Select(m => $"    {names.Written(m)};\n"));
        return $"{names.Written(All[entry % Whats].Prefab)} {{{(body.Length > 0 ? "\n" + body : " ")}}}";
    }

    /// <summary>The module that spawns them.</summary>
    public static string Source
    {
        get
        {
            var made = new StringBuilder($"module {Module};\n{SceneKits.Usings}\npublic Entity {Spawner}(uint entry)\n{{\n    Entity made = ENTITY_NONE;\n    switch (entry) {{\n");
            for (uint entry = 0; entry < Whats * (1 + Backgrounds.Length); entry++)
                if (entry < Whats || All[entry % Whats].Shaded)
                    made.Append($"        case {entry}: made = cmd.Spawn({string.Join(", ", Members(entry).Prepend(All[entry % Whats].Prefab))}); break;\n");
            return made.Append("    }\n    return made;\n}\n").ToString();
        }
    }

    private static IEnumerable<string> Members(uint entry)
    {
        (Widget widget, uint depth) = (All[entry % Whats], entry / Whats);
        string size = depth == 0 ? "float2(640, 400)" : widget.Name == "Row" ? "float2(240, 72)" : "float2(240, 120)";
        return widget.Members.Select(m => m.Replace(Size, size, StringComparison.Ordinal).Replace(Shade, Backgrounds[depth == 0 ? 0 : depth - 1], StringComparison.Ordinal));
    }

    private static IEnumerable<Widget> PartsOf(Widget widget) => widget.Parts.SelectMany(p => PartsOf(p).Prepend(p));

    private static Widget Pressed(string name, string words) => new(name, "ui.Button", ["ui.Box(minSize: float2(160, 44), padding: 12)", $"ui.buttonText(\"{words}\", 18)"]);

    private static Widget Primary(string name, string words) => new(name, "ui.Button",
        ["ui.Box(minSize: float2(160, 44), padding: 12)", "ui.Style(background: theme.ThemePrimary, textColour: theme.ThemeTextSelected, cornerRadius: 4)", $"ui.buttonText(\"{words}\", 18)"]);

    private static Widget Switch() => new("Switch", "slider.SwitchBox", ["slider.Switch(on: true, shown: 1)"]);
    private static Widget Tab(string words, params string[] more) => new("Tab", "ui.Button", ["ui.Box(minSize: float2(110, 36), padding: 12)", $"ui.buttonText(\"{words}\", 16)", .. more]);
    private static Widget Choice(uint value, string words) => new("Choice", "menu.Item", [$"menu.MenuItem(value: {value})", $"text.makeText(\"{words}\", 14)"]);
}
