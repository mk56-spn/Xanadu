using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A theme's code editor: its chrome and its syntax colours, by what a token is rather than by language. A language's
/// highlighter maps its token kinds onto these (<see cref="UiCodeRole"/>), so the code theme lives in the GPU table
/// with the rest.
/// </summary>
public sealed record UiCodeColours
{
    public Color Background { get; init; } = Palette.Background;
    public Color Gutter { get; init; } = new("#4a5578");
    public Color Box { get; init; } = new(1, 1, 1, 0.10f);
    public Color Inlay { get; init; } = new("#93a4cf");
    public Color InlayPill { get; init; } = new(0.55f, 0.65f, 0.95f, 0.10f);
    public Color CaretLine { get; init; } = new(1, 1, 1, 0.04f);
    public Color Selection { get; init; } = new(0.35f, 0.55f, 1f, 0.30f);
    public Color SwatchRing { get; init; } = new(1, 1, 1, 0.35f);
    public Color IndentGuide { get; init; } = new(1, 1, 1, 0.07f);
    public Color StrayIndent { get; init; } = new(0.98f, 0.57f, 0.24f, 0.22f);
    public Color OpenChevron { get; init; } = new(1, 1, 1, 0.18f);

    /// <summary>Anything no token colours.</summary>
    public Color Plain { get; init; } = new("#d8def0");
    public Color Keyword { get; init; } = new("#c792ea");
    public Color Type { get; init; } = new("#7fb8e6");

    /// <summary>A type family's wider members (two, three, four wide): the same blue, brighter as they grow.</summary>
    public Color Type2 { get; init; } = new("#a3cdf2");
    public Color Type3 { get; init; } = new("#c4e0fa");
    public Color Type4 { get; init; } = new("#eaf5ff");

    /// <summary>A type the language's library gives.</summary>
    public Color LibraryType { get; init; } = new("#ffcb6b");

    /// <summary>The code's own types: the library's yellow, paler.</summary>
    public Color OwnType { get; init; } = new("#ffe4a3");
    public Color Namespace { get; init; } = new("#89ddcb");
    public Color Function { get; init; } = new("#82aaff");

    /// <summary>An XSlang <c>system</c> name: warm amber, apart from helper functions.</summary>
    public Color System { get; init; } = new("#ff9e64");

    /// <summary>A fragment function (<c>shade</c>, or called inside <c>each fragment</c>) and the <c>fragment</c> keyword.</summary>
    public Color Fragment { get; init; } = new("#ff7eb6");

    public Color Number { get; init; } = new("#f78c6c");
    public Color String { get; init; } = new("#c3e88d");
    public Color Attribute { get; init; } = new("#4fa35e");

    /// <summary>Attributes the library adds, apart from the language's own.</summary>
    public Color LibraryAttribute { get; init; } = new("#ff9cac");
    public Color Comment { get; init; } = new("#6b7a99");

    /// <summary>The library's constants: a number's family, warmer.</summary>
    public Color LibraryConstant { get; init; } = new("#ffb86c");

    /// <summary>A value the code declares, at any scope: constants, uniforms, state, locals, parameters, enum cases. A quiet warm tint, there are many of them.</summary>
    public Color Variable { get; init; } = new("#dcc9a8");

    /// <summary>A field after a dot: tinted off the plain text, quieter than a call.</summary>
    public Color Member { get; init; } = new("#a6c4dc");

    /// <summary>A colour swizzle's letters (<c>.rgb</c>, <c>.a</c>), each in its channel's colour.</summary>
    public Color ChannelR { get; init; } = new("#ff7a7a");
    public Color ChannelG { get; init; } = new("#7fe0a0");
    public Color ChannelB { get; init; } = new("#7ab8ff");
    public Color ChannelA { get; init; } = new("#c9cfe0");

    /// <summary>A loop's index by how deep the loop is nested (cycling past the third), so nested ones read apart.</summary>
    public Color LoopIndex1 { get; init; } = new("#ff8fb8");
    public Color LoopIndex2 { get; init; } = new("#9fe870");
    public Color LoopIndex3 { get; init; } = new("#7fd6e8");

    /// <summary>A line holding a problem: an error's, a warning's.</summary>
    public Color ErrorLine { get; init; } = new(0.94f, 0.27f, 0.27f, 0.12f);
    public Color WarningLine { get; init; } = new(0.98f, 0.75f, 0.14f, 0.10f);

    /// <summary>Behind every place of the name at the caret: where it is read, and where it is declared or given a value.</summary>
    public Color Usage { get; init; } = new(0.45f, 0.60f, 1f, 0.20f);
    public Color WriteUsage { get; init; } = new(1f, 0.55f, 0.40f, 0.22f);

    /// <summary>Behind every match of a find, and brighter behind the one selected.</summary>
    public Color Match { get; init; } = new(1f, 0.80f, 0.25f, 0.22f);
    public Color CurrentMatch { get; init; } = new(1f, 0.80f, 0.25f, 0.55f);

    /// <summary>The colours in the GPU table's order, from <see cref="UiPaint.Slot.CodeBackground"/>.</summary>
    internal Color[] InOrder() =>
    [
        Background, Gutter, Box, Inlay, InlayPill, CaretLine, Selection, SwatchRing, IndentGuide, StrayIndent, OpenChevron,
        Plain, Keyword, Type, Type2, Type3, Type4, LibraryType, OwnType, Namespace, Function, System, Fragment, Number, String, Attribute,
        LibraryAttribute, Comment, LibraryConstant, Variable, Member, ChannelR, ChannelG, ChannelB, ChannelA, LoopIndex1, LoopIndex2, LoopIndex3, ErrorLine, WarningLine,
        Usage, WriteUsage, Match, CurrentMatch,
    ];
}
