using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ui.document</c>'s <c>Row</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ManualRow
{
    public const uint Line = 1, Ink = 2, Clicks = 4;
    public float Height, Top, Width;
    public uint Fill, FirstPiece, Pieces, Key, Flags;
}

/// <summary><c>ui.document</c>'s <c>Piece</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ManualPiece
{
    public const uint Grow = 1 << 16, Right = 1 << 17, Code = 1 << 18, Drag = 1 << 19, Clicks = 1 << 20;
    public Words64 Chars;
    public Kinds64 Syntax;
    public float Width, Size;
    public uint Style, Key;

    [InlineArray(16)]
    public struct Words64 { private uint _word; }

    [InlineArray(8)]
    public struct Kinds64 { private uint _word; }
}

/// <summary>A face of <c>engine.text</c>.</summary>
internal enum ManualFace : uint { Sans, Mono, Light, Semibold, Bold }

/// <summary>A theme colour of <c>ui.theme</c>, by its number there.</summary>
internal enum ManualInk : uint { Inset = 1, Text = 7, Dim = 8, Accent = 10, Good = 12, Warn = 13, Muted = 19, Bright = 20, None = 255 }

/// <summary>A piece of a row before it is packed: <paramref name="Width"/> 0 is as wide as its words.</summary>
internal readonly record struct ManualSpan(string Text, float Size = 15, ManualInk Ink = ManualInk.Text, ManualFace Face = ManualFace.Sans, float Width = 0, uint Flags = 0, uint Key = 0);

/// <summary>
/// A column of the Manual as <c>ui.document</c> rows: headings, paragraphs wrapped to its width, code in its colours, ruled
/// lines, and what a click on a row does.
/// </summary>
internal sealed class ManualRows(float width, List<Action> actions)
{
    private const int MostChars = 64, MostPieces = 7;
    public const float CodeSize = 14, CodeHeight = 22;

    /// <summary>What <c>engine.text</c> has after ASCII, in its order.</summary>
    private const string Extras = "…—–·×÷°±→←↑↓▶◀└─│•§‘’“”≤≥≠²³µπéü";

    private static readonly HashSet<string> NoNames = [];

    /// <summary>The colours of code, in the order <see cref="Kind"/> numbers them.</summary>
    public static readonly TokenKind[] Kinds =
    [
        TokenKind.Plain, TokenKind.Keyword, TokenKind.Type, TokenKind.LibraryType, TokenKind.CodeType, TokenKind.Namespace, TokenKind.Function,
        TokenKind.System, TokenKind.Fragment, TokenKind.Number, TokenKind.Text, TokenKind.Attribute, TokenKind.Comment, TokenKind.LibraryConstant,
        TokenKind.Variable, TokenKind.Member,
    ];

    public List<ManualRow> Rows { get; } = [];
    public List<ManualPiece> Pieces { get; } = [];
    public float Height { get; private set; }

    public void Gap(float height) => Row(height, []);

    public void Row(float height, IEnumerable<ManualSpan> spans, uint flags = 0, Action? click = null, ManualInk fill = ManualInk.None, float rowWidth = 0)
    {
        ManualSpan[] cut = [.. spans.SelectMany(Cut).Take(MostPieces)];
        if (click is not null)
            actions.Add(click);
        Rows.Add(new ManualRow
        {
            Height = height, Top = Height, Width = rowWidth > 0 ? rowWidth : width, Fill = (uint)fill, FirstPiece = (uint)Pieces.Count, Pieces = (uint)cut.Length,
            Key = (uint)actions.Count, Flags = flags | (click is null ? 0 : ManualRow.Clicks),
        });
        Height += height;
        foreach (ManualSpan span in cut)
            Pieces.Add(Pack(span));
    }

    /// <summary>Things to do, side by side, each its own click.</summary>
    public void Choices(params (string Text, Action Click)[] choices)
    {
        var spans = new List<ManualSpan>();
        foreach ((string text, Action click) in choices)
        {
            actions.Add(click);
            spans.AddRange([new(text, Ink: ManualInk.Bright, Flags: ManualPiece.Clicks, Key: (uint)actions.Count), new("", Width: 26)]);
        }
        Row(32, spans[..^1]);
    }

    /// <summary>A heading over a line of ink, with a quiet note at its right.</summary>
    public void Heading(string text, string note = "") => Row(30,
        [new(text, 14, ManualInk.Bright, ManualFace.Semibold, Flags: ManualPiece.Grow), new(note, 13, ManualInk.Muted)], ManualRow.Ink);

    /// <summary>A paragraph; <c>`code`</c> in it is set as code.</summary>
    public void Paragraph(string text, float size = 17, float height = 28, ManualInk ink = ManualInk.Text, ManualFace face = ManualFace.Sans, Action? click = null)
    {
        var line = new List<ManualSpan>();
        float used = 0;
        bool code = false;
        foreach (string part in text.Split('`'))
        {
            var words = new System.Text.StringBuilder();
            foreach (string word in part.Split(' ').SelectMany((word, i) => i == 0 ? new[] { word } : [" ", word]).Where(word => word.Length > 0))
            {
                float wide = Width(word, size, code) * (face == ManualFace.Semibold ? 1.05f : 1);
                if (used + wide > width && word != " ")
                {
                    line.Add(Span(words.ToString().TrimEnd()));
                    Row(height, line, click: click);
                    line = [];
                    words.Clear();
                    used = 0;
                }
                if (used == 0 && word == " ")
                    continue;
                words.Append(word);
                used += wide;
            }
            if (words.Length > 0)
                line.Add(Span(words.ToString()));
            code = !code;
        }
        if (line.Count > 0)
            Row(height, line, click: click);
        ManualSpan Span(string words) => code ? new(words, size - 1.5f, ink, ManualFace.Mono) : new(words, size, ink, face);
    }

    /// <summary>A line of code in its colours. The number at <paramref name="drag"/>, <paramref name="shown"/> now, can be dragged.</summary>
    public void Code(string line, float indent = 0, float rowWidth = 0, ManualInk fill = ManualInk.None, (int At, int Length, string Shown)? drag = null)
    {
        var spans = new List<ManualSpan>();
        if (indent > 0)
            spans.Add(new("", Width: indent));
        if (drag is var (at, length, shown))
            spans.AddRange([CodeSpan(line[..at]), CodeSpan(shown) with { Flags = ManualPiece.Code | ManualPiece.Drag }, CodeSpan(line[(at + length)..])]);
        else
            spans.Add(CodeSpan(line));
        Row(CodeHeight, spans, fill: fill, rowWidth: rowWidth);
    }

    public static ManualSpan CodeSpan(string text) => new(text, CodeSize, Face: ManualFace.Mono, Flags: ManualPiece.Code);

    /// <summary>A ruled line: code, then what it means, on as many lines as it takes.</summary>
    public void Meaning(string code, float codeWidth, string meaning, Action? click = null)
    {
        List<string> lines = Wrapped(meaning, width - codeWidth, 15);
        for (int i = 0; i < lines.Count; i++)
        {
            ManualSpan head = i == 0 ? CodeSpan(code) with { Width = codeWidth } : new("", Width: codeWidth);
            Row(lines.Count == 1 ? 30 : i == lines.Count - 1 ? 26 : 24, [head, new(lines[i])], i == lines.Count - 1 ? ManualRow.Line : 0, click);
        }
    }

    public static List<string> Wrapped(string text, float width, float size)
    {
        List<string> lines = [""];
        foreach (string word in text.Split(' '))
        {
            string longer = lines[^1].Length == 0 ? word : lines[^1] + " " + word;
            if (Width(longer, size, false) > width && lines[^1].Length > 0)
                lines.Add(word);
            else
                lines[^1] = longer;
        }
        return lines;
    }

    /// <summary>How wide words are drawn. The estimate for the interface's boxes runs generous, by about a sixth.</summary>
    private static float Width(string text, float size, bool code) =>
        code ? text.Length * 0.6f * (size - 1.5f) : UiTextMetrics.Width(text, size) * 0.91f;

    /// <summary>A span in pieces of at most 64 characters, cut after a space where there is one.</summary>
    private static IEnumerable<ManualSpan> Cut(ManualSpan span)
    {
        string text = span.Text;
        // One with a width, or that takes what is left, is one box: more words than fit in it end in dots.
        if (text.Length > MostChars && (span.Width > 0 || (span.Flags & ManualPiece.Grow) != 0))
            text = text[..text.LastIndexOf(' ', MostChars - 2)] + "…";
        while (text.Length > MostChars)
        {
            int space = text.LastIndexOf(' ', MostChars - 1) + 1, at = space > 0 ? space : MostChars;
            yield return span with { Text = text[..at] };
            text = text[at..];
        }
        if (text.Length > 0 || span.Width > 0 || (span.Flags & ManualPiece.Grow) != 0)
            yield return span with { Text = text };
    }

    private static ManualPiece Pack(ManualSpan span)
    {
        var piece = new ManualPiece { Width = span.Width, Size = span.Size, Style = (uint)span.Face | (uint)span.Ink << 8 | span.Flags, Key = span.Key };
        for (int i = 0; i < span.Text.Length; i++)
        {
            char c = span.Text[i];
            int extra = Extras.IndexOf(c);
            piece.Chars[i >> 2] |= (uint)(c is >= ' ' and <= '~' ? c : extra >= 0 ? 127 + extra : '?') << ((i & 3) * 8);
        }
        if ((span.Flags & ManualPiece.Code) != 0)
            foreach (Token token in SlangSyntax.Tokens(span.Text, NoNames, NoNames))
                for (int i = token.Start; i < token.End; i++)
                    piece.Syntax[i >> 3] |= Kind(token.Kind) << ((i & 7) * 4);
        return piece;
    }

    private static uint Kind(TokenKind kind) => (uint)Math.Max(0, Array.IndexOf(Kinds, kind switch
    {
        TokenKind.Width2 or TokenKind.Width3 or TokenKind.Width4 => TokenKind.Type, TokenKind.LibraryAttribute => TokenKind.Attribute, _ => kind,
    }));
}
