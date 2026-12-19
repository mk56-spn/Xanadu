using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What turns the UI's plain <see cref="TextEditor"/> into the Slang editor, hearing its signals (<see cref="SlangEditorSignals"/>):
/// each token in its kind's colour, brackets in their owner's colour (the pair
/// at the caret lit and boxed, an unmatched one red), each loop's index in a
/// colour by its nesting, colour swizzles by channel, names that do nothing
/// faded (<see cref="SlangUnused"/>), the library's parameter names as inlays,
/// a colour square in front of each colour constant (<see cref="SlangColours"/>),
/// problems as marked lines, and the completion list taking
/// its keys and clicks first. Enter after <c>{</c> indents a step; <c>}</c>
/// typed on an empty line steps back one. An opening bracket brings its
/// closer with the caret between; typing that closer steps over it, and
/// Backspace inside an empty pair removes both.
/// <para>
/// Shift+F6 on a name the code declares renames it in place: every place of it is
/// boxed and typing changes them all. Enter, or the caret leaving the name, keeps
/// the new name; Esc puts the old one back.
/// </para>
/// <para>
/// Ctrl+B, or Ctrl+click, on a name the code declares puts the caret on its declaration;
/// a name declared elsewhere (the library's) goes to <see cref="Ide"/>.
/// </para>
/// </summary>
internal sealed partial class SlangEditorHost(SlangHints hints, SlangColours colourConstants, CompletionPopup popup, UsagesPopup? usages = null)
{
    /// <summary>Each letter of a colour swizzle (<c>.rgb</c>, <c>.a</c>, <c>.bgra</c>) in its own channel's colour.</summary>
    private static readonly Dictionary<char, Color> Channels = new()
    {
        ['r'] = UiCodeRole.ChannelR,
        ['g'] = UiCodeRole.ChannelG,
        ['b'] = UiCodeRole.ChannelB,
        ['a'] = UiCodeRole.ChannelA,
    };

    /// <summary>A loop's index, by how deep the loop is nested (cycling past the last), so nested ones read apart.</summary>
    private static readonly Color[] LoopIndexes = [UiCodeRole.LoopIndex1, UiCodeRole.LoopIndex2, UiCodeRole.LoopIndex3];

    /// <summary>How much of its colour a name that does nothing keeps, the rest being the background.</summary>
    private const float FadedStrength = 0.4f;

    /// <summary>Each opening bracket's closer, typed for it.</summary>
    private static readonly Dictionary<char, char> Pairs = new() { ['('] = ')', ['['] = ']', ['{'] = '}' };
    private static readonly HashSet<char> Closers = [')', ']', '}'];

    /// <summary>The completion list, and the template it writes in being filled.</summary>
    public CompletionPopup Completion => popup;

    /// <summary>IDE-level callbacks (save, cross-file go-to, problem/tab/history navigation).</summary>
    public SlangIdeActions Ide { get; init; }

    /// <summary>The colour each stack entry's name takes where it is declared (<c>shade</c>, <c>deform</c>, …).</summary>
    public IReadOnlyDictionary<string, Color> EntryColours { get; init; } = new Dictionary<string, Color>();

    [GeneratedRegex(@"^\s*[\w:<>]+\s+(\w+)\s*\(")]
    private static partial Regex Declared();

    /// <summary>The stack's other files as they are now: what they name isn't faded here as never used.</summary>
    public Func<IEnumerable<string>>? Elsewhere { get; init; }

    /// <summary>The text can't be edited: Shift+F6 doesn't start a rename.</summary>
    public bool ReadOnly { get; set; }
    /// <summary>The text is XSlang (an .xs file): its own words (each, once, reads, …) are keywords in it.</summary>
    public bool XSlang { get; private set; }

    /// <summary>Another text was put in the editor: drops what was worked out for the last one.</summary>
    public void Load(bool readOnly, bool xslang) { ReadOnly = readOnly; XSlang = xslang; _rename.Stop(); popup.Template.Stop(); usages?.Dismiss(); _analysis.Forget(); _brackets.Forget(); _usages.Forget(); }

    /// <summary>F2's rename in place, while one is under way.</summary>
    private readonly InPlaceRename _rename = new();

    /// <summary>Whether a rename is under way: completion stays shut meanwhile.</summary>
    public bool IsRenaming => _rename.Active;

    /// <summary>Ends a rename where it stands (undo moved the text under it).</summary>
    public void StopRename() => _rename.Stop();

    /// <summary>Starts renaming the name at (or just before) the caret, if the code declares it; true when it did.</summary>
    public bool StartRename(TextBuffer buffer)
    {
        if (ReadOnly || !_rename.Start(buffer)) return false;
        popup.Dismiss(buffer); usages?.Dismiss();
        return true;
    }

    /// <summary>Lists every usage of the name at the caret in the Show Usages popup.</summary>
    public bool ShowUsages(TextBuffer buffer) { _rename.Stop(); popup.Dismiss(buffer); return Ide.ShowUsages?.Invoke(buffer) == true; }

    /// <summary>Ends a rename and closes completion and Show Usages, before a list or refactor takes over.</summary>
    public void Settle(TextBuffer buffer) { _rename.Stop(); popup.Dismiss(buffer); usages?.Dismiss(); }

    /// <summary>A step per brace open at the line's start, one fewer when it starts with the closing one.</summary>
    public int? IndentFor(TextBuffer buffer, int line) => _indent.For(buffer, line, Tokens);

    /// <summary>What Slang and the lint found, by 1-based line; the first on a line is the one shown.</summary>
    public IReadOnlyList<SlangProblem> Problems
    {
        get;
        set { if (!ReferenceEquals(field, value)) _version++; field = value; }
    } = [];

    /// <summary>The float3s the last compile took as colours, with the text each covered.</summary>
    public IReadOnlyList<(ColourConversion Place, string Text)> ColourConversions
    {
        get;
        set { if (!ReferenceEquals(field, value)) _version++; field = value; }
    } = [];

    /// <summary>Live watched values at line ends (0-based line -> text) and GPU perf notes right-aligned on lines.</summary>
    public IReadOnlyDictionary<int, string> WatchInlays { get; private set; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<int, (string Text, Color Colour)> PerfNotes { get; private set; } = new Dictionary<int, (string, Color)>();

    public void SetWatchInlays(Dictionary<int, string> next)
    {
        if (WatchInlays.Count == next.Count && next.All(pair => WatchInlays.TryGetValue(pair.Key, out string? v) && v == pair.Value)) return;
        WatchInlays = next; _version++;
    }

    /// <summary>The pixel inspector's values at line ends (0-based line -> text, and a swatch for a colour).</summary>
    public IReadOnlyDictionary<int, (string Text, Color? Swatch)> InspectInlays { get; private set; } = new Dictionary<int, (string, Color?)>();

    public void SetInspectInlays(IReadOnlyDictionary<int, (string Text, Color? Swatch)> next)
    {
        if (InspectInlays.Count == next.Count && next.All(p => InspectInlays.TryGetValue(p.Key, out var v) && v == p.Value)) return;
        InspectInlays = next; _version++;
    }

    public void SetPerfNotes(Dictionary<int, (string Text, Color Colour)> next)
    {
        if (PerfNotes.Count == next.Count && next.All(p => PerfNotes.TryGetValue(p.Key, out var v) && v == p.Value)) return;
        PerfNotes = next; _version++;
    }

    private int _version;

    /// <summary>Problems or conversions swapped for a new list, a rename begun, typed or ended, the library's names read.</summary>
    public int Version => HashCode.Combine(_version, hints.Version, _rename.Active, _rename.Name, ReadOnly, XSlang, _analysis.Landed);

    /// <summary>The inlay in front of a float3 taken as a colour, read as the cast it stands for.</summary>
    private const string ConversionLabel = "(colour)";

    /// <summary>The names that do nothing, found again whenever the text changes.</summary>
    public IReadOnlyList<Faded> Faded => _analysis.Faded;

    private readonly EditorAnalysis _analysis = new();
    private readonly BraceIndent _indent = new();
    private readonly EditorBrackets _brackets = new();
    private readonly CaretUsages _usages = new();

    /// <summary>What the hover box says of a place: the suggestion on its word, or why the name is faded; null for neither.</summary>
    public (string Text, Color Colour)? NoteAt(TextBuffer buffer, int line, int column)
    {
        if (ProblemMarks.SuggestionAt(Problems, buffer, line, column) is { } suggestion)
            return (suggestion, UiRole.Good);

        foreach (Faded faded in _analysis.Faded)
        {
            if (faded.Line == line && faded.Column <= column && column < faded.Column + faded.Length)
                return (faded.Reason, UiRole.Warn);
        }

        return null;
    }

    private List<Token> Tokens(string line) => SlangSyntax.Tokens(line, hints.Types, hints.Namespaces, hints.Aliases, hints.Attributes, _analysis.Declared, hints);
    private List<Token> Tokens(TextBuffer buffer, int line) => _analysis.Roles.Mark(line, buffer.Lines[line], _analysis.Declared.Mark(line, Tokens(buffer.Lines[line])));

    public void Prepare(TextBuffer buffer, List<TextCell> boxed, List<TextSpan> lit, List<TextBand> bands)
    {
        _rename.Follow(buffer, boxed);
        if (!_rename.Active) _usages.Prepare(buffer, lit, _analysis.NamesFor(buffer));
        _analysis.Follow(buffer, Elsewhere, XSlang);
        bands.AddRange(_analysis.Bands); _brackets.Prepare(buffer, HashCode.Combine(hints.Version, _analysis.Landed), line => Tokens(buffer, line), boxed);
    }

    public void Decorate(TextBuffer buffer, int line, TextLineDecor decor)
    {
        string text = buffer.Lines[line];
        // Each column's colour: its token's, then a bracket's over it; runs are where it stays the same.
        var colours = new Color?[text.Length];
        foreach (Token token in Tokens(buffer, line))
        {
            for (int c = token.Start; c < token.End && c < text.Length; c++)
                colours[c] = SlangTokenColours.Of(token.Kind);
        }

        // A stack entry where it is declared (a type, the name, then its bracket), in its role's colour.
        if (EntryColours.Count > 0 && Declared().Match(text) is { Success: true } declared
            && EntryColours.TryGetValue(declared.Groups[1].Value, out Color entry))
        {
            Group name = declared.Groups[1];
            for (int c = name.Index; c < name.Index + name.Length; c++)
                colours[c] = entry;
        }

        foreach (LoopIndex index in _analysis.Loops)
        {
            if (index.Line != line)
                continue;
            for (int c = index.Column; c < index.Column + index.Length && c < text.Length; c++)
                colours[c] = LoopIndexes[index.Depth % LoopIndexes.Length];
        }

        // A swizzle of colour channels only: right after a dot, one to four of r g b a, then the word ends.
        for (int dot = text.IndexOf('.'); dot >= 0; dot = text.IndexOf('.', dot + 1))
        {
            int end = dot + 1;
            while (end < text.Length && Channels.ContainsKey(text[end]))
                end++;
            bool swizzle = end - dot - 1 is >= 1 and <= 4 && (end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                           && dot > 0 && !char.IsDigit(text[dot - 1]);
            for (int c = dot + 1; swizzle && c < end; c++)
                colours[c] = Channels[text[c]];
        }

        foreach (Faded faded in _analysis.Faded)
        {
            if (faded.Line != line)
                continue;
            for (int c = faded.Column; c < faded.Column + faded.Length && c < text.Length; c++)
                colours[c] = UiPaint.Faded(colours[c] ?? UiCodeRole.Plain, FadedStrength);
        }

        _brackets.Colour(line, colours);

        for (int start = 0; start < text.Length;)
        {
            int end = start + 1;
            while (end < text.Length && colours[end] == colours[start])
                end++;
            if (colours[start] is { } colour)
                decor.Runs.Add(new TextRun(start, end, colour));
            start = end;
        }

        foreach (InlayHint hint in hints.For(text))
            decor.Inlays.Add(new TextInlay(hint.Column, hint.Label));
        foreach ((ColourConversion place, string covered) in ColourConversions)
        {
            if (place.Line == line && place.Column + covered.Length <= text.Length
                && string.CompareOrdinal(text, place.Column, covered, 0, covered.Length) == 0)
                decor.Inlays.Add(new TextInlay(place.Column, ConversionLabel));
        }
        foreach (ColourUse use in colourConstants.In(text, _analysis.Colours))
            decor.Inlays.Add(TextInlay.ColourSwatch(use.Column, new Color(use.Colour.X, use.Colour.Y, use.Colour.Z, use.Colour.W)));
        if (WatchInlays.TryGetValue(line, out string? watched))
            decor.Inlays.Add(new TextInlay(text.Length, "  " + watched));
        if (InspectInlays.TryGetValue(line, out (string Text, Color? Swatch) seen))
        {
            // The sort below puts a swatch after the text at its column: the colour follows its value.
            decor.Inlays.Add(new TextInlay(text.Length, "  " + PixelInspect.Mark + seen.Text + (seen.Swatch is null ? "" : " ")));
            if (seen.Swatch is { } swatch)
                decor.Inlays.Add(TextInlay.ColourSwatch(text.Length, swatch));
        }
        if (PerfNotes.TryGetValue(line, out (string Text, Color Colour) perf))
            decor.RightNote = perf;
        // Swatches go in front of a name, hints in front of an argument: at one column the swatch sits nearer the text.
        decor.Inlays.Sort((a, b) => a.Column != b.Column ? a.Column.CompareTo(b.Column) : (a.Swatch is null ? 0 : 1).CompareTo(b.Swatch is null ? 0 : 1));

        decor.Mark = ProblemMarks.For(Problems, line);
    }

    public bool TakeKey(TextBuffer buffer, Key key, bool shift, bool ctrl, bool alt = false)
    {
        if (key == Key.S && ctrl && !shift && !alt) { Ide.Save?.Invoke(); return Ide.Save is not null; }
        if (key == Key.B && ctrl && !shift && !alt) return GoToDeclaration(buffer);
        if (key == Key.F7 && alt && !shift) return ShowUsages(buffer);
        if (key == Key.F6 && shift && !ctrl && !alt) return StartRename(buffer);
        if (key == Key.F2 && !ctrl && !alt) return Ide.NextProblem?.Invoke(shift) == true;
        if (key == Key.F4 && ctrl && !shift && !alt) return Ide.CloseTab?.Invoke() == true;
        if (key == Key.Space && ctrl && !alt && !ReadOnly) { usages?.Dismiss(); popup.RequestOpen(); return true; }
        if (key == Key.M && ctrl && shift && !alt && _brackets.PartnerAt(buffer) is { } partner) { buffer.Place(partner.Line, partner.Column); return true; }
        if (alt && !shift && key is Key.Left or Key.Right)
            return (ctrl ? Ide.Navigate : Ide.SwitchTab)?.Invoke(key == Key.Left ? -1 : 1) == true;

        if (_rename.Active && key is Key.Escape or Key.Enter or Key.KpEnter && !alt)
        {
            if (key == Key.Escape)
                _rename.PutBack(buffer);
            _rename.Stop();
            return true;
        }

        if (usages is { Open: true })
        {
            if (key == Key.Escape) { usages.Dismiss(); return true; }
            if (!shift && !ctrl && !alt && key is Key.Up or Key.Down or Key.Pageup or Key.Pagedown or Key.Enter or Key.KpEnter or Key.Tab)
            {
                if (key is Key.Up or Key.Pageup) usages.Move(key == Key.Up ? -1 : -5);
                else if (key is Key.Down or Key.Pagedown) usages.Move(key == Key.Down ? 1 : 5);
                else if (usages.Accept() is { } picked) Ide.JumpToUsage?.Invoke(picked);
                return true;
            }
        }

        if (popup.Open)
        {
            if (key == Key.Escape) { popup.Dismiss(buffer); return true; }
            if (!shift && !ctrl && !alt && key is Key.Up or Key.Down or Key.Enter or Key.Tab)
            {
                if (key == Key.Up) popup.Move(-1);
                else if (key == Key.Down) popup.Move(1);
                else popup.Accept(buffer);
                return true;
            }
        }

        if (ReadOnly)
            return false;

        string line = buffer.Lines[buffer.Line];
        char? previous = buffer.Column > 0 ? line[buffer.Column - 1] : null;
        char? next = buffer.Column < line.Length ? line[buffer.Column] : null;

        if (key == Key.Backspace && !ctrl && !alt && !buffer.HasSelection && previous is { } open && Pairs.TryGetValue(open, out char close) && next == close)
        {
            buffer.Replace(buffer.Column - 1, buffer.Column + 1, "");
            return true;
        }

        if (key is Key.Enter or Key.KpEnter && !shift && !ctrl && !alt && line[..buffer.Column].TrimEnd().EndsWith('{'))
        {
            bool closing = !buffer.HasSelection && line[buffer.Column..].TrimStart().StartsWith('}');
            buffer.DeleteSelection();
            buffer.NewLine(TextBuffer.Indent, TextEditorRequesting.WantedIndent(buffer, buffer.Line, IndentFor));
            if (closing)
            {
                int caret = buffer.Column;
                buffer.NewLine(-TextBuffer.Indent);
                buffer.Place(buffer.Line - 1, caret);
            }
            return true;
        }

        return false;
    }

    public bool TakeTyped(TextBuffer buffer, string text)
    {
        string line = buffer.Lines[buffer.Line];
        char? next = buffer.Column < line.Length ? line[buffer.Column] : null;
        if (text.Length == 1 && !buffer.HasSelection)
        {
            char typed = text[0];
            // A closer typed in front of the same closer steps over it.
            if (Closers.Contains(typed) && next == typed)
            {
                buffer.MoveColumn(1);
                return true;
            }

            // An opener brings its closer, the caret between, unless it sits right before other text.
            if (Pairs.TryGetValue(typed, out char close) && (next is null || char.IsWhiteSpace(next.Value) || Closers.Contains(next.Value) || next is ';' or ','))
            {
                buffer.Insert($"{typed}{close}");
                buffer.MoveColumn(-1);
                return true;
            }
        }

        // A closing brace typed on a line of only spaces steps back one indent.
        string before = line[..buffer.Column];
        if (text != "}" || buffer.HasSelection || before.Length < TextBuffer.Indent || before.Trim().Length != 0)
            return false;
        buffer.Replace(buffer.Column - TextBuffer.Indent, buffer.Column, "}");
        return true;
    }

    public bool TakePress(TextBuffer buffer, Vector2 point)
    {
        if (usages?.Click(point, out UsageEntry? picked) == true) { if (picked is { } p) Ide.JumpToUsage?.Invoke(p); return true; }
        return popup.Click(buffer, point);
    }

    public bool TakeCtrlClick(TextBuffer buffer) => GoToDeclaration(buffer);
    public string LineComment => "//";

    /// <summary>Puts the caret on the declaration of the name at it, or lists its usages when already on the declaration.</summary>
    public bool GoToDeclaration(TextBuffer buffer)
    {
        (int Line, int Column)? found = SlangRename.Declaration(buffer.Lines, buffer.Line, buffer.Column)
            ?? (buffer.Column > 0 ? SlangRename.Declaration(buffer.Lines, buffer.Line, buffer.Column - 1) : null);
        if (found is not { } at) return Ide.GoElsewhere?.Invoke(buffer) == true;
        string declLine = buffer.Lines[at.Line];
        int end = at.Column;
        while (end < declLine.Length && (char.IsLetterOrDigit(declLine[end]) || declLine[end] == '_')) end++;
        if (at.Line == buffer.Line && buffer.Column >= at.Column && buffer.Column <= end) return ShowUsages(buffer);
        Ide.BeforeJump?.Invoke(); _rename.Stop(); popup.Dismiss(buffer); usages?.Dismiss();
        buffer.Place(at.Line, at.Column);
        return true;
    }
}
