using System;
using System.Collections.Generic;
using System.Linq;

namespace XSlang.Frames;

/// <summary><c>actions Moves in Screen.Playing { Left: KeyF, KeyLeft; Save: Ctrl + KeyS; }</c>.</summary>
/// <param name="Within">The states' values they are listened to in, as written; none for always.</param>
public sealed record ActionsItem(Span At, int Line, string Name, IReadOnlyList<string> Within, IReadOnlyList<ActionLine> Actions) : Item(At, Line);

/// <summary>An action and the keys it starts with, up to three, each the names that are pressed together.</summary>
public sealed record ActionLine(int Line, string Name, IReadOnlyList<IReadOnlyList<string>> Keys);

/// <summary>Reads an <c>actions</c> block (Docs/xslang/frame-lists.md §7.7). <see cref="ActionWriter"/> writes them out.</summary>
public static class FrameActions
{
    /// <summary>The binds an action has, and the keys of one.</summary>
    internal const int Binds = 3, Together = 3;

    /// <summary>Whether <c>actions Name {</c> or <c>actions Name in …</c> is next.</summary>
    internal static bool Ahead(Cursor cursor)
    {
        int k = cursor.Peek().Is("public") ? 1 : 0;
        return cursor.Peek(k).Is("actions") && cursor.Peek(k + 1).IsWord && (cursor.Peek(k + 2).Is("{") || cursor.Peek(k + 2).Is("in"));
    }

    internal static ActionsItem Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("actions");
        string name = cursor.Name();
        List<string> within = [];
        if (cursor.Accept("in"))
            do
                within.Add(State(cursor, name));
            while (cursor.Accept(","));
        cursor.Expect("{");
        List<ActionLine> actions = [];
        while (!cursor.Accept("}"))
        {
            int line = cursor.Peek().Line;
            string action = cursor.Name();
            if (actions.Exists(a => a.Name == action))
                throw cursor.Error($"actions {name} has {action} twice: put its keys together, as in '{action}: KeyA, KeyB;'");
            List<IReadOnlyList<string>> keys = [];
            if (cursor.Accept(":"))
                do
                    keys.Add(Keys(cursor, action));
                while (cursor.Accept(","));
            if (keys.Count > Binds)
                throw cursor.Error($"{action} has {keys.Count} binds, and an action has {Binds} at most");
            if (!cursor.Accept(";"))
                throw cursor.Error($"an action is its name and its keys: '{action}: KeyF, PadLeft;'");
            actions.Add(new ActionLine(line, action, keys));
        }
        cursor.Accept(";");
        if (actions.Count == 0)
            throw new XsError(cursor.Label, first.Line, $"actions {name} has none: write 'Jump: KeySpace, PadSouth;' in it");
        return new ActionsItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, within, actions) { Exported = exported };
    }

    private static string State(Cursor cursor, string name)
    {
        string state = cursor.Name();
        while (cursor.Accept("."))
            state += "." + cursor.Name();
        return state.Contains('.') ? state : throw cursor.Error($"actions {name} are for a value of a state: 'actions {name} in Screen.Playing {{ … }}'");
    }

    private static List<string> Keys(Cursor cursor, string action)
    {
        List<string> keys = [];
        do
            keys.Add(cursor.Name());
        while (cursor.Accept("+"));
        return keys.Count <= Together ? keys : throw cursor.Error($"{action}: {Together} keys can go together at most");
    }
}
