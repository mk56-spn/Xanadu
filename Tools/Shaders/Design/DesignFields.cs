using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xanadu.Host.Tools.ShaderEditing;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>One of the values a choice gives a field: what it is called, what the source has for it, and its numbers.</summary>
internal readonly record struct DesignOption(string Name, string Code, params float[] Value);

/// <summary>What a field is chosen from. <paramref name="Columns"/> is how the list is laid out; at 0 its options are buttons side by side.</summary>
internal sealed record DesignList(uint Columns, uint Marks, params DesignOption[] Options);

/// <summary>
/// A field of a component as the properties panel has it, and what it is without being set. <paramref name="Default"/> has
/// its numbers; <paramref name="Scale"/> is what the panel shows for one of the field's units.
/// </summary>
internal sealed record DesignField(string Name, string Label, float[] Default, float Step = 1, float Minimum = -100000, float Maximum = 100000, int Decimals = 0)
{
    public DesignList? List { get; init; }
    public float Scale { get; init; } = 1;

    /// <summary>A switch: <c>true</c> or <c>false</c> in the source.</summary>
    public bool Bool { get; init; }

    /// <summary>Two halves in one word, for which one number stands when they are the same.</summary>
    public bool Halves { get; init; }

    /// <summary>The value as the source has it, in the names <see cref="SceneKits"/> has for the modules.</summary>
    public string Code(float[] value) => Bool ? value[0] != 0 ? "true" : "false"
        : List?.Options.FirstOrDefault(o => Same(o.Value, value)).Code is { } code ? code
        : value.Length == 1 || Halves && value[0] == value[1] ? Number(value[0]) : $"float{value.Length}({string.Join(", ", value.Select(Number))})";

    public static bool Same(float[] a, float[] b) => a.Length == b.Length && a.Zip(b).All(p => MathF.Abs(p.First - p.Second) < 1e-4f);

    private static string Number(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>
/// A component of the library's whose fields the panel has. One with a <paramref name="Switch"/> can be put on a widget and
/// taken off by it, unless the widget is made from one of <paramref name="GivenBy"/>, which have it.
/// </summary>
internal sealed record DesignPart(string Section, string Module, string Component, string? Switch, string[] GivenBy, params DesignField[] Fields)
{
    /// <summary>What the source calls it, in the names <see cref="SceneKits"/> has for the modules.</summary>
    public string Type => $"{SceneKits.NameOf(Module)}.{Component}";
}

/// <summary>A tag of <c>ui.ui2d</c> the panel has a switch for.</summary>
internal sealed record DesignTag(string Section, string Tag, string Label);

/// <summary>What the properties panel has for a widget, in its order.</summary>
internal static class DesignFields
{
    public const string Layout = "Layout", Inside = "Children", Words = "Text", Look = "Look", Turn = "Transform", Behaviour = "Behaviour";

    private static readonly DesignList Edges = new(0, 0, new("Start", "0", 0), new("Middle", "0.5", 0.5f), new("End", "1", 1));

    private static readonly DesignList Colours = new(2, IdePropRow.Swatches,
    [
        .. new[]
        {
            ("Surface", "Surface"), ("Inset", "Inset"), ("Button", "Button"), ("Hover", "Hover"), ("Pressed", "Pressed"), ("Selected", "Selected"), ("Primary", "Primary"),
            ("Text", "Text"), ("Dim text", "TextDim"), ("Selected text", "TextSelected"), ("Accent", "Accent"), ("Edge", "Edge"), ("Good", "Good"), ("Warning", "Warn"), ("Bad", "Bad"),
            ("Backing", "Backing"), ("Backdrop", "Backdrop"), ("Hairline", "Hairline"), ("Raised", "Raised"), ("Muted text", "TextMuted"), ("Bright text", "TextBright"), ("Selected row", "SelectedRow"),
        }.Select((c, i) => new DesignOption(c.Item1, "theme.Theme" + c.Item2, i)),
        new("On hover", "theme.ThemeClear", 254), new("None", "theme.ThemeNone", 255),
    ]);

    private static readonly DesignList Shapes = new(4, IdePropRow.Icons,
    [
        .. """
           Folder File Search Play Pause StepForward StepBack Restart Layers Cube Gauge Clock Terminal Table Sliders Code Graph
           Save Undo Picture Book Contrast Plus ChevronRight ChevronDown Close Dots Expand Warning Check Columns Diamond Eye Wave Lock
           Record Skip Chip Target Menu SkipBack
           ArrowUp ArrowDown ArrowOut Duplicate Trash Column Row Grid Scroll Card Spacer Divider Tabs Dialog
           Letter Heading Button Checkbox Radio Switch Slider Progress Field Number Dropdown Star Heart Home User Gear
           """.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select((name, i) => new DesignOption(name, "icons.Shape." + name, i)),
    ]);

    private static readonly DesignList Anchors = new(3, 0,
    [
        .. from y in new[] { (0f, "Top"), (0.5f, "Middle"), (1f, "Bottom") }
           from x in new[] { (0f, "left"), (0.5f, "centre"), (1f, "right") }
           select new DesignOption($"{y.Item2} {x.Item2}", string.Create(CultureInfo.InvariantCulture, $"float2({x.Item1}, {y.Item1})"), x.Item1, y.Item1),
    ]);

    public static readonly DesignField Size = new("size", "Size", [32], 0.25f, 4, 400);
    public static readonly DesignField Face = new("face", "Font", [0])
    {
        List = new(1, 0, new("Regular", "text.Sans", 0), new("Light", "text.SansLight", 2), new("Semibold", "text.SansSemibold", 3), new("Bold", "text.SansBold", 4), new("Code", "text.Mono", 1)),
    };
    public static readonly DesignField TextAlign = new("align", "Align", [0]) { List = new(0, 0, new("Left", "text.TextLeft", 0), new("Centre", "text.TextCentre", 1), new("Right", "text.TextRight", 2)) };
    public static readonly DesignField Tracking = new("tracking", "Spacing", [0], 0.002f, -0.2f, 2, 3);

    /// <summary>A line of text, whose words have a row of their own. The source makes it with <c>makeText</c>, whatever made it before.</summary>
    public static readonly DesignPart Text = new(Words, SceneKits.Text, "Text", null, [], Size, Face, TextAlign, Tracking);

    public static readonly DesignPart Position = new(Layout, SceneKits.Ui, "Position", "Placed freely", [],
        new("offset", "Offset", [0, 0]), new("anchor", "From", [0, 0]) { List = Anchors });
    public static readonly DesignPart Stack = new(Inside, SceneKits.Ui, "Stack", "In a line", ["Column", "Row"],
        new("direction", "Direction", [0]) { List = new(0, 0, new("Down", "ui.Vertical", 0), new("Across", "ui.Horizontal", 1)) },
        new("columns", "Columns", [0], 0.05f, 0, 24), new("gap", "Gap", [0], 0.25f, 0, 1000),
        new("align", "Align", [-1]) { List = new(0, 0, [new("Stretch", "ui.Stretch", -1), .. Edges.Options]) }, new("justify", "Along", [0]) { List = Edges });

    public static readonly DesignPart[] Parts =
    [
        Position,
        new(Layout, SceneKits.Ui, "Grow", "Fills free room", ["Spacer", "List"], new DesignField("weight", "Share", [0], 0.02f, 0, 1000, 2)),
        new(Layout, SceneKits.Ui, "Box", null, [], new("minSize", "Least size", [0, 0], 1, 0), new("padding", "Padding", [0, 0], 0.25f, 0, 1000) { Halves = true }),
        Stack,
        new(Inside, SceneKits.Ui, "Scroll", "Scrolls", ["List"]),
        Text,
        new(Look, SceneKits.Ui, "Style", null, [], new("background", "Background", [255]) { List = Colours }, new("textColour", "Text colour", [7]) { List = Colours },
            new("cornerRadius", "Corners", [0], 0.25f, 0, 1000)),
        new(Look, SceneKits.Ui, "Border", "Border", ["Card"], new("colour", "Colour", [17]) { List = Colours },
            new("sides", "Sides", [15]) { List = new(1, 0, new("All", "ui.AllSides", 15), new("Left", "ui.Left", 1), new("Top", "ui.Top", 2), new("Right", "ui.Right", 4), new("Bottom", "ui.Bottom", 8),
                new("Top and bottom", "ui.Top | ui.Bottom", 10), new("Left and right", "ui.Left | ui.Right", 5)) },
            new("width", "Width", [1], 0.05f, 0, 64, 1)),
        new(Look, SceneKits.Ui, "Shadow", "Shadow", [], new("blur", "Blur", [24], 0.25f, 0, 400), new("drop", "Drop", [8], 0.25f), new("opacity", "Opacity", [0.3f], 0.005f, 0, 1, 2)),
        new(Turn, SceneKits.Ui, "Pose", "Transform", [], new("move", "Move", [0, 0]), new("scale", "Scale", [1], 0.005f, 0, 100, 2),
            new("turn", "Turn", [0], 0.5f, -3600, 3600, 1) { Scale = 180 / MathF.PI }, new("skew", "Skew", [0, 0], 0.005f, -10, 10, 2), new("pivot", "Pivot", [0.5f, 0.5f], 0.005f, -10, 10, 2)),
        new("Icon", SceneKits.Icons, "Icon", null, [], new("shape", "Icon", [0]) { List = Shapes }, new("size", "Size", [16], 0.25f, 4, 1000), new("colour", "Colour", [8]) { List = Colours },
            new("stroke", "Stroke", [1.5f], 0.02f, 0.25f, 20, 2)),
        new("Switch", SceneKits.Slider, "Switch", null, [], new DesignField("on", "On", [0]) { Bool = true }),
        new("Slider", SceneKits.Slider, "Slider", null, [], new("value", "Value", [0], 0.01f, Decimals: 2), new("minimum", "Lowest", [0], 0.01f, Decimals: 2), new("maximum", "Highest", [1], 0.01f, Decimals: 2)),
        new("Number", SceneKits.Number, "Number", null, [], new("value", "Value", [0], 0.01f, Decimals: 2), new("step", "Step", [0.01f], 0.001f, 0, Decimals: 3), new("minimum", "Lowest", [-1e30f], 0.01f, -1e30f, 1e30f, 2),
            new("maximum", "Highest", [1e30f], 0.01f, -1e30f, 1e30f, 2), new("decimals", "Decimals", [2], 0.02f, 0, 6)),
        new("Field", SceneKits.Field, "FieldSettings", null, [], new("maxLength", "Longest", [64], 0.1f, 0, 64),
            new("characters", "Takes", [0]) { List = new(0, 0, new("Anything", "fields.AnyCharacters", 0), new("Numbers", "fields.NumberCharacters", 1)) }),
        new("Progress", SceneKits.Controls, "Progress", null, [], new DesignField("value", "Done", [0.5f], 0.005f, 0, 1, 2)),
        new("Menu item", SceneKits.Menu, "MenuItem", null, [], new DesignField("value", "Value", [0], 0.05f, 0)),
    ];

    public static readonly DesignTag[] Tags =
    [
        new(Words, "ClipText", "Cut off to fit"), new(Behaviour, "Hidden", "Hidden"), new(Behaviour, "Control", "Takes clicks"), new(Behaviour, "Focusable", "Takes focus"),
        new(Behaviour, "HandlesKeys", "Handles keys"), new(Behaviour, "Selected", "Selected"),
    ];

    /// <summary>The panel's sections in order; those of the game's own components come after.</summary>
    public static readonly string[] Sections = [Layout, Inside, .. Parts.Select(p => p.Section).Append(Behaviour).Except([Layout, Inside, Words, Look, Turn, Behaviour]), Words, Look, Turn, Behaviour];

    /// <summary>Every list, and where each one's options start among them all.</summary>
    public static readonly DesignList[] Lists = [.. Parts.SelectMany(p => p.Fields).Select(f => f.List).OfType<DesignList>().Distinct(ReferenceEqualityComparer.Instance).Cast<DesignList>()];
    public static string[] Options => [.. Lists.SelectMany(l => l.Options).Select(o => o.Name)];
    public static uint FirstOf(DesignList list) => (uint)Lists.TakeWhile(l => !ReferenceEquals(l, list)).Sum(l => l.Options.Length);
}
