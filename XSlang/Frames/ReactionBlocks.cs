using System.Text;

namespace XSlang.Frames;

/// <summary>One reaction block of a <c>scene</c>'s entity or a <c>prefab</c>.</summary>
/// <param name="Kind"><c>when</c>, <c>always</c> or <c>on</c>. An <c>each letter</c> outside a block is in an <c>always</c> of its own.</param>
/// <param name="Header">The condition of a <c>when</c>, the event of an <c>on</c>; null for <c>always</c>.</param>
public sealed record ReactionBlock(string Kind, string? Header, IReadOnlyList<ReactionStep> Steps, Span At, int Line);

/// <summary>One statement of a reaction block, and the line it starts on.</summary>
public abstract record ReactionStep(int Line);

/// <summary>A statement of an <c>on</c> that runs as written, its lines kept.</summary>
public sealed record StatementStep(int Line, string Text) : ReactionStep(Line);

/// <summary><c>[flash] Component.field = value [: motion];</c>.</summary>
/// <param name="Op"><c>=</c>, or in an <c>on</c> <c>+=</c>, <c>-=</c>, <c>*=</c>, <c>/=</c>.</param>
public sealed record DriveStep(int Line, string Target, string Op, string Value, string? Motion, bool Flash) : ReactionStep(Line);

/// <summary><c>[flash] each letter [in span]: effect(arguments) [: motion] [, stagger(seconds)];</c>.</summary>
/// <param name="Arguments">Each argument's name, when written, and its value.</param>
public sealed record LetterStep(int Line, string? Span, string Effect, IReadOnlyList<(string? Name, string Value)> Arguments,
    string? Motion, string Stagger, bool Flash) : ReactionStep(Line);

/// <summary>Reads <c>when</c>, <c>always</c>, <c>on</c> and <c>each letter</c> in scenes and prefabs (Docs/xslang/reactive-ui.md §6, §7).</summary>
internal static class ReactionBlocks
{
    internal static bool Ahead(Cursor cursor)
    {
        Token t = cursor.Peek();
        return t.Is("when") && cursor.Peek(1).Is("(")
            || t.Is("always") && cursor.Peek(1).Is("{")
            || t.Is("on") && cursor.Peek(1).IsWord
            || LettersAhead(cursor);
    }

    internal static ReactionBlock Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        if (LettersAhead(cursor))
            return Block("always", null, [Letters(cursor)]);
        string kind = cursor.Take().Text;
        string? header = null;
        if (kind == "when")
        {
            cursor.Expect("(");
            header = Until(cursor, ")");
            cursor.Expect(")");
            if (header.Length == 0)
                throw cursor.Error(first, "a when needs a condition");
        }
        else if (kind == "on")
            header = cursor.Type();

        cursor.Expect("{");
        List<ReactionStep> steps = [];
        HashSet<string> locals = [];
        while (!cursor.Accept("}"))
        {
            if (cursor.Done)
                throw cursor.Error(first, $"this {kind} is never closed");
            steps.Add(Step(cursor, kind, locals));
        }

        return Block(kind, header, steps);

        ReactionBlock Block(string kind, string? header, IReadOnlyList<ReactionStep> steps) =>
            new(kind, header, steps, new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line);
    }

    private static bool LettersAhead(Cursor cursor)
    {
        int k = cursor.Peek().Is("flash") ? 1 : 0;
        return cursor.Peek(k).Is("each") && cursor.Peek(k + 1).Is("letter");
    }

    private static ReactionStep Step(Cursor cursor, string kind, HashSet<string> locals)
    {
        Token at = cursor.Peek();
        if (LettersAhead(cursor))
        {
            LetterStep letters = Letters(cursor);
            return letters.Flash && kind != "on" ? throw cursor.Error(at, "flash belongs in an 'on'") : letters;
        }

        if (Drive(cursor, locals) is { } drive)
        {
            if (kind == "on")
                return drive;
            if (drive.Flash)
                throw cursor.Error(at, "flash belongs in an 'on'");
            return drive.Op == "=" ? drive : throw cursor.Error(at, $"'{drive.Op}' belongs in an 'on': this {kind} runs every frame");
        }

        if (kind != "on" || at.Is("flash"))
            throw cursor.Error(at, $"{(at.Is("flash") ? "flash" : kind)} takes 'Component.field = value : motion;' or 'each letter: effect;'");
        // 'float2 p = …;' makes p the block's own, not a component to drive.
        if (at.IsWord && cursor.Peek(1).IsWord && !at.Is("return"))
            locals.Add(cursor.Peek(1).Text);
        return new StatementStep(at.Line, Statement(cursor));
    }

    /// <summary>A step that drives a field if one is next; otherwise the cursor stays.</summary>
    private static DriveStep? Drive(Cursor cursor, HashSet<string> locals)
    {
        int from = cursor.At;
        Token at = cursor.Peek();
        bool flash = cursor.Accept("flash");
        int words = cursor.At;
        while (cursor.Peek().IsWord && cursor.Peek(1).Is(".") && cursor.Peek(2).IsWord)
            cursor.At += 2;
        if (cursor.At == words || locals.Contains(cursor.Tokens[words].Text) || !cursor.Peek().IsWord
            || cursor.Peek(1).Text is not ("=" or "+=" or "-=" or "*=" or "/="))
        {
            cursor.At = from;
            return null;
        }

        cursor.At++;
        string target = cursor.Text(words, cursor.At), op = cursor.Take().Text;
        string value = Until(cursor, ":", ";");
        if (value.Length == 0)
            throw cursor.Error(at, $"{target} needs a value");
        string? motion = cursor.Accept(":") ? Motion(cursor, ";") : null;
        cursor.Expect(";");
        return new DriveStep(at.Line, target, op, value, motion, flash);
    }

    private static LetterStep Letters(Cursor cursor)
    {
        int line = cursor.Peek().Line;
        bool flash = cursor.Accept("flash");
        cursor.Expect("each");
        cursor.Expect("letter");
        string? span = cursor.Accept("in") ? cursor.Name() : null;
        cursor.Expect(":");
        string effect = cursor.Name();
        List<(string?, string)> arguments = [];
        if (cursor.Accept("("))
        {
            while (!cursor.Accept(")"))
            {
                string? name = null;
                if (cursor.Peek().IsWord && cursor.Peek(1).Is(":"))
                {
                    name = cursor.Name();
                    cursor.Expect(":");
                }

                arguments.Add((name, Until(cursor, ",", ")")));
                cursor.Accept(",");
            }
        }

        string? motion = null;
        if (cursor.Accept(":") && !cursor.Peek().Is("stagger"))
            motion = Motion(cursor, ",", ";");
        else if (cursor.Peek().Is("stagger"))
            cursor.At--;
        string stagger = "0.0";
        if (cursor.Accept(",") || cursor.Accept(":"))
        {
            cursor.Expect("stagger");
            cursor.Expect("(");
            stagger = Until(cursor, ")");
            cursor.Expect(")");
        }

        cursor.Expect(";");
        return new LetterStep(line, span, effect, arguments, motion, stagger, flash);
    }

    /// <summary>A motion as called: <c>spring(0.25)</c>. Its arguments go in order, as any function's do.</summary>
    private static string Motion(Cursor cursor, params ReadOnlySpan<string> stops)
    {
        int from = cursor.At;
        string motion = Until(cursor, stops);
        if (motion.Length == 0 || !cursor.Tokens[from].IsWord)
            throw cursor.Error(cursor.Tokens[from], "a motion is a function: 'spring(0.25)'");
        for (int k = from + 1; k + 1 < cursor.At; k++)
            if (cursor.Tokens[k].IsWord && cursor.Tokens[k + 1].Is(":") && (cursor.Tokens[k - 1].Is("(") || cursor.Tokens[k - 1].Is(",")))
                throw cursor.Error(cursor.Tokens[k], $"a motion's arguments go in order, without '{cursor.Tokens[k].Text}:'");
        return motion;
    }

    /// <summary>The text up to a stop outside any bracket, which is left; the <c>:</c> of a <c>? :</c> is none.</summary>
    private static string Until(Cursor cursor, params ReadOnlySpan<string> stops)
    {
        int from = cursor.At, depth = 0, choices = 0;
        for (; !cursor.Done; cursor.At++)
        {
            Token t = cursor.Peek();
            if (depth == 0 && t.Is(":") && choices > 0)
            {
                choices--;
                continue;
            }

            if (depth == 0)
                foreach (string stop in stops)
                    if (t.Is(stop))
                        return Lines(cursor, from);
            if (depth == 0 && (t.Is(";") || t.Is("}")))
                break;
            depth += Depth(t);
            choices += depth == 0 && t.Is("?") ? 1 : 0;
        }

        throw cursor.Error($"expected '{stops[0]}'");
    }

    /// <summary>A whole statement: up to its <c>;</c>, or the <c>}</c> of its block and any <c>else</c>.</summary>
    private static string Statement(Cursor cursor)
    {
        int from = cursor.At, depth = 0;
        while (!cursor.Done)
        {
            Token t = cursor.Take();
            depth += Depth(t);
            if (depth < 0)
                break;
            if (depth == 0 && (t.Is(";") || t.Is("}") && !cursor.Peek().Is("else") && !cursor.Peek().Is(";")))
                return Lines(cursor, from);
        }

        throw cursor.Error(cursor.Tokens[from], "this statement never ends");
    }

    private static int Depth(Token t) => t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;

    /// <summary>The text from a token to the cursor, each token on the line of the text it is on in the file.</summary>
    private static string Lines(Cursor cursor, int from)
    {
        var text = new StringBuilder();
        for (int k = from; k < cursor.At; k++)
        {
            Token t = cursor.Tokens[k];
            if (k > from && t.Line > cursor.Tokens[k - 1].Line)
                text.Append('\n', t.Line - cursor.Tokens[k - 1].Line);
            else if (k > from && t.Start > cursor.Tokens[k - 1].End)
                text.Append(' ');
            text.Append(t.Text);
        }

        return text.ToString();
    }
}
