using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XSlang.Frames;

/// <summary><c>motion Fly loop beats 4 { … }</c>.</summary>
/// <param name="Length">What it lasts, as written or to its last key or mark.</param>
public sealed record MotionItem(Span At, int Line, string Name, bool Loops, bool Beats, double Length, IReadOnlyList<MotionTrack> Tracks,
    IReadOnlyList<MotionMark> Marks) : Item(At, Line);

/// <summary>The keys of one field: <c>Wing Turned.angle { 0: 1; 2: 3 : smooth; }</c>.</summary>
/// <param name="Part">The part's name as written; null for the entity that plays the motion.</param>
public sealed record MotionTrack(int Line, string? Part, string Component, string Field, IReadOnlyList<MotionKey> Keys)
{
    /// <summary>A field called <c>rotation</c> is a unit quaternion.</summary>
    public bool Turns => Field == "rotation" || Field.EndsWith(".rotation", StringComparison.Ordinal);
}

/// <param name="Easing">The function its value comes by, as written; null for a straight line.</param>
public sealed record MotionKey(int Line, double Time, string Value, string? Easing);

/// <summary><c>at 0.5: cmd.Emit(Flap(self));</c>, or a block in place of the statement.</summary>
public sealed record MotionMark(int Line, double Time, string Code);

/// <summary>Reads a <c>motion</c> (Docs/xslang/frame-lists.md §7.5). <see cref="MotionWriter"/> writes them out as systems.</summary>
public static class FrameMotions
{
    /// <summary>Whether <c>motion Name {</c>, or one with <c>loop</c>, <c>beats</c> or a length before the brace, is next.</summary>
    internal static bool Ahead(Cursor cursor)
    {
        int k = cursor.Peek().Is("public") ? 1 : 0;
        if (!cursor.Peek(k).Is("motion") || !cursor.Peek(k + 1).IsWord)
            return false;
        for (k += 2; cursor.Peek(k).Is("loop") || cursor.Peek(k).Is("beats") || cursor.Peek(k).Kind == TokenKind.Number; k++) { }
        return cursor.Peek(k).Is("{");
    }

    internal static MotionItem Parse(Cursor cursor)
    {
        HashSet<string> aliases = Aliases(cursor.Tokens);
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("motion");
        string name = cursor.Name();
        bool loops = false, beats = false;
        double? length = null;
        while (!cursor.Accept("{"))
        {
            if (cursor.Accept("loop"))
                loops = true;
            else if (cursor.Accept("beats"))
                beats = true;
            else
                length = Time(cursor);
        }
        var tracks = new List<MotionTrack>();
        var marks = new List<MotionMark>();
        while (!cursor.Accept("}"))
        {
            if (cursor.Peek().Is("at") && cursor.Peek(1).Kind == TokenKind.Number)
                marks.Add(Mark(cursor));
            else
                tracks.Add(Track(cursor, name, aliases));
        }
        cursor.Accept(";");
        double last = tracks.SelectMany(t => t.Keys).Select(k => k.Time).Concat(marks.Select(m => m.Time)).DefaultIfEmpty().Max();
        if (tracks.Count == 0 && marks.Count == 0)
            throw new XsError(cursor.Label, first.Line, $"motion {name} moves nothing: write 'Component.field {{ 0: a; 1: b; }}' in it");
        if (length < last)
            throw new XsError(cursor.Label, first.Line, $"motion {name} lasts {Written(length.Value)}, and it has a key or mark at {Written(last)}");
        if (tracks.GroupBy(t => (t.Part, t.Component, t.Field)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new XsError(cursor.Label, twice.Last().Line, $"motion {name} has {twice.Key.Component}.{twice.Key.Field} of the same part twice: put its keys together");
        return new MotionItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, loops, beats, length ?? last, tracks, marks) { Exported = exported };
    }

    internal static string Written(double number) => number.ToString("0.0########", CultureInfo.InvariantCulture);

    /// <summary>The file's <c>using … as</c> names, which a component's name may start with.</summary>
    private static HashSet<string> Aliases(IReadOnlyList<Token> tokens)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int k = 1; k + 1 < tokens.Count; k++)
            if (tokens[k].Is("as") && tokens[k + 1].IsWord)
                names.Add(tokens[k + 1].Text);
        return names;
    }

    private static MotionMark Mark(Cursor cursor)
    {
        Token at = cursor.Expect("at");
        double time = Time(cursor);
        cursor.Expect(":");
        int from = cursor.At;
        if (cursor.Peek().Is("{"))
            cursor.Block();
        else
        {
            cursor.Expression();
            if (!cursor.Peek().Is(";"))
                throw cursor.Error("a mark is one statement, or some in braces: 'at 0.5: cmd.Emit(Step(self));'");
            cursor.Take();
        }
        return new MotionMark(at.Line, time, cursor.Text(from, cursor.At));
    }

    private static MotionTrack Track(Cursor cursor, string motion, HashSet<string> aliases)
    {
        Token at = cursor.Peek();
        string moved = Dotted(cursor);
        string? part = null;
        if (cursor.Peek().IsWord)
            (part, moved) = (moved, Dotted(cursor));
        string[] words = moved.Split('.');
        int component = aliases.Contains(words[0]) ? 2 : 1;
        if (words.Length <= component || !cursor.Peek().Is("{"))
            throw new XsError(cursor.Label, at.Line, $"motion {motion}: write what it moves as 'Component.field {{ time: value; … }}', with a part's name before it for a part");
        cursor.Expect("{");
        var keys = new List<MotionKey>();
        while (!cursor.Accept("}"))
        {
            int line = cursor.Peek().Line;
            double time = Time(cursor);
            cursor.Expect(":");
            string value = Value(cursor);
            string? easing = cursor.Accept(":") ? cursor.Expression() : null;
            cursor.Expect(";");
            if (keys.Count > 0 && time <= keys[^1].Time)
                throw new XsError(cursor.Label, line, $"motion {motion}: the key at {Written(time)} comes after the one at {Written(keys[^1].Time)}, put them in order");
            keys.Add(new MotionKey(line, time, value, easing));
        }
        if (keys.Count == 0)
            throw new XsError(cursor.Label, at.Line, $"motion {motion}: {moved} has no keys");
        return new MotionTrack(at.Line, part, string.Join(".", words[..component]), string.Join(".", words[component..]), keys);
    }

    private static string Dotted(Cursor cursor)
    {
        string name = cursor.Name();
        while (cursor.Accept("."))
            name += "." + cursor.Name();
        return name;
    }

    private static double Time(Cursor cursor)
    {
        Token token = cursor.Peek();
        if (token.Kind != TokenKind.Number || !double.TryParse(token.Text.TrimEnd('f', 'u', 'h'), NumberStyles.Float, CultureInfo.InvariantCulture, out double time))
            throw cursor.Error("a time is a number, 0 or more: '0.5: value;'");
        cursor.Take();
        return time;
    }

    /// <summary>A key's value: up to the <c>:</c> of its easing or the <c>;</c>, past those of a <c>a ? b : c</c>.</summary>
    private static string Value(Cursor cursor)
    {
        int from = cursor.At, depth = 0, choices = 0;
        for (; !cursor.Done; cursor.Take())
        {
            Token token = cursor.Peek();
            if (depth == 0 && (token.Is(";") || token.Is("}") || (token.Is(":") && choices-- == 0)))
                break;
            if (token.Is("?") && depth == 0)
                choices++;
            depth += token.Is("(") || token.Is("[") || token.Is("{") ? 1 : token.Is(")") || token.Is("]") || token.Is("}") ? -1 : 0;
        }
        return cursor.At == from ? throw cursor.Error("expected the key's value") : cursor.Text(from, cursor.At);
    }
}
