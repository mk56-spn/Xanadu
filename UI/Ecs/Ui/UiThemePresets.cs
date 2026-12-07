using System.Collections.Generic;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>A named look to pick from: the interface's roles or the code editor's colours.</summary>
public readonly record struct UiPreset<T>(string Name, T Look);

/// <summary>
/// Looks a tool can wear in place of its built-in theme, picked apart: the interface (<see cref="Interface"/>) and the
/// code editor's colours (<see cref="Code"/>). Each list starts with the built-in. A preset of the interface keeps
/// the code colours it is given (<see cref="Compose"/>).
/// </summary>
public static class UiThemePresets
{
    private static readonly Color Clear = new(0f, 0f, 0f, 0f);

    /// <summary>
    /// After JetBrains' Rider Melon Dark (rider-theme-pack, RiderMelonDark.theme.json): neutral greys, muted blue
    /// selection, soft blue links.
    /// </summary>
    private static readonly UiThemeRoles MelonDark = UiThemes.Tools with
    {
        Name = "Melon Dark",
        Primary = new UiTone(new("#2d3f60"), new("#eeeeee")),
        Secondary = new UiTone(new("#424447"), new("#c0c0c6")),
        Quiet = new UiTone(Clear, new("#9999a8")),
        Danger = new UiTone(new("#753937"), new("#ff9794")),
        Chosen = new UiTone(new("#4c679e"), new("#eeeeee")),
        Surface = new("#323232"),
        Backing = new(0f, 0f, 0f, 0.35f),
        Edge = new("#585858"),
        Text = new("#c0c0c6"),
        TextDim = new("#9999a8"),
        Accent = new("#789adb"),
        Inset = new("#2c2c2c"),
        Raised = new("#3b3b3b"),
        Selected = new("#354f85"),
        Focus = new("#5f94ff"),
        Backdrop = new("#2b2b2b"),
        TextBright = new("#eeeeee"),
        TextMuted = new("#6a6a70"),
        EdgeSubtle = new("#404040"),
        GridLine = new("#383838"),
        Field = new("#303030"),
        FieldFocused = new("#2d3f60"),
        Greyed = new("#383838"),
        Good = new("#85c46c"),
        Warn = new("#edba68"),
        Bad = new("#db5860"),
        Categories =
        [
            new("#c9a26d"), new("#ffd49e"), new("#66c3cc"), new("#39cc9b"), new("#c191ff"),
            new("#85c46c"), new("#ed94c0"), new("#9999a8"), new("#585858"), new("#edba68"),
        ],
    };

    /// <summary>Cool slate blues and frosted cyan, in the spirit of the Nord palette.</summary>
    private static readonly UiThemeRoles Frost = UiThemes.Tools with
    {
        Name = "Frost",
        Primary = new UiTone(new("#4c6a8f"), new("#eceff4")),
        Secondary = new UiTone(new("#434c5e"), new("#d8dee9")),
        Quiet = new UiTone(Clear, new("#a3adc2")),
        Danger = new UiTone(new("#8c434b"), new("#eceff4")),
        Chosen = new UiTone(new("#5e81ac"), new("#eceff4")),
        Surface = new("#2e3440"),
        Backing = new(0.08f, 0.1f, 0.13f, 0.4f),
        Edge = new("#4c566a"),
        Text = new("#d8dee9"),
        TextDim = new("#a3adc2"),
        Accent = new("#88c0d0"),
        Inset = new("#272c36"),
        Raised = new("#3b4252"),
        Selected = new("#4c6a8f"),
        Focus = new("#88c0d0"),
        Backdrop = new("#242933"),
        TextBright = new("#eceff4"),
        TextMuted = new("#7b869a"),
        EdgeSubtle = new("#3b4252"),
        GridLine = new("#353c4a"),
        Field = new("#272c36"),
        FieldFocused = new("#34405a"),
        Greyed = new("#363c48"),
        Good = new("#a3be8c"),
        Warn = new("#ebcb8b"),
        Bad = new("#bf616a"),
        Categories =
        [
            new("#ebcb8b"), new("#d08770"), new("#88c0d0"), new("#8fbcbb"), new("#b48ead"),
            new("#a3be8c"), new("#bf616a"), new("#a3adc2"), new("#4c566a"), new("#81a1c1"),
        ],
    };

    /// <summary>The interface looks, the built-in first.</summary>
    public static readonly IReadOnlyList<UiPreset<UiThemeRoles>> Interface =
    [
        new("Xanadu", UiThemes.Tools),
        new("Melon Dark", MelonDark),
        new("Frost", Frost),
    ];

    /// <summary>
    /// After JetBrains' Rider Melon Dark editor scheme (colorSchemes/RiderMelonDark.xml): blue keywords, violet calls,
    /// tan and cream types, green fields, pink numbers, teal strings.
    /// </summary>
    private static readonly UiCodeColours MelonDarkCode = new()
    {
        Background = new("#262626"),
        Gutter = new("#808080"),
        Inlay = new("#787878"),
        InlayPill = new("#343434"),
        CaretLine = new("#202424"),
        Selection = new(0.03f, 0.2f, 0.37f, 0.85f),
        IndentGuide = new("#404040"),
        OpenChevron = new("#666666"),
        Plain = new("#d0d0d0"),
        Keyword = new("#6c95eb"),
        Type = new("#6c95eb"),
        Type2 = new("#86a8ef"),
        Type3 = new("#a2bcf3"),
        Type4 = new("#bed1f7"),
        LibraryType = new("#c9a26d"),
        OwnType = new("#ffd49e"),
        Namespace = new("#39cc9b"),
        Function = new("#c191ff"),
        System = new("#ffb86c"),
        Fragment = new("#ff7eb6"),
        Number = new("#ed94c0"),
        String = new("#66c3cc"),
        Attribute = new("#39cc9b"),
        LibraryAttribute = new("#c9a26d"),
        Comment = new("#909090"),
        LibraryConstant = new("#85c46c"),
        Variable = new("#adeb96"),
        Member = new("#85c46c"),
    };

    /// <summary>Frosted blues for types and keywords, the aurora's warm colours for values.</summary>
    private static readonly UiCodeColours FrostCode = new()
    {
        Background = new("#2e3440"),
        Gutter = new("#4c566a"),
        Inlay = new("#7b869a"),
        InlayPill = new("#3b4252"),
        CaretLine = new("#3b4252"),
        Selection = new(0.37f, 0.5f, 0.67f, 0.35f),
        IndentGuide = new("#3b4252"),
        Plain = new("#d8dee9"),
        Keyword = new("#81a1c1"),
        Type = new("#8fbcbb"),
        Type2 = new("#a6cccb"),
        Type3 = new("#bddbda"),
        Type4 = new("#d4eae9"),
        LibraryType = new("#88c0d0"),
        OwnType = new("#b3dbe6"),
        Namespace = new("#8fbcbb"),
        Function = new("#88c0d0"),
        System = new("#d08770"),
        Fragment = new("#e08ca8"),
        Number = new("#b48ead"),
        String = new("#a3be8c"),
        Attribute = new("#d08770"),
        LibraryAttribute = new("#ebcb8b"),
        Comment = new("#616e88"),
        LibraryConstant = new("#c9a8c4"),
        Variable = new("#e5d3a8"),
        Member = new("#b9c7da"),
    };

    /// <summary>The code editor's looks, the built-in first.</summary>
    public static readonly IReadOnlyList<UiPreset<UiCodeColours>> Code =
    [
        new("Xanadu", UiThemes.Tools.Code),
        new("Melon Dark", MelonDarkCode),
        new("Frost", FrostCode),
    ];

    /// <summary>The interface <paramref name="ui"/> wearing the code colours <paramref name="code"/>.</summary>
    public static UiThemeRoles Compose(UiThemeRoles ui, UiCodeColours code) => ui with { Code = code };
}
