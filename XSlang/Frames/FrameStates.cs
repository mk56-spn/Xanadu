using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XSlang.Frames;

/// <summary><c>state Screen { Menu, Playing }</c>, or <c>state Pause in Screen.Playing { Running, Paused }</c>.</summary>
/// <param name="Within">The state's value it is there in, as written; null when it is always there.</param>
public sealed record StateItem(Span At, int Line, string Name, string? Within, IReadOnlyList<string> Values) : Item(At, Line);

/// <summary>
/// A game's states (Docs/xslang/frame-lists.md §7.2): each is an enum, a singleton with what it is now and next, and part of one
/// change at the top of <c>Frame</c>, which runs the <c>[Leave]</c> lists, deletes what was only there <c>During</c> the state
/// left, and runs the <c>[Enter]</c> lists. All of it is written out as frame lists before the program is read.
/// </summary>
public static class FrameStates
{
    /// <summary>The module of what every program with states has by name, with no <c>using</c>.</summary>
    internal const string Module = "spine.states";

    private const string During = "During";

    /// <summary>What a state's singleton is named by, after the state's own name.</summary>
    private const string Kept = "State";

    /// <summary>The value of a state that isn't there: one within another that is elsewhere.</summary>
    private const string None = "None";

    private const string Source = $$"""
        module {{Module}};
        public component {{During}} { uint state; }
        """;

    private sealed record State(StateItem Item, string File, string? Uses, int Number)
    {
        public (State Of, string Value)? Within { get; set; }
        public string Name => Item.Name;
        public string Row => (Uses is null ? "" : Uses + ".") + Name + Kept;
        public string Value(string value) => (Uses is null ? "" : Uses + ".") + Name + "." + value;
    }

    private sealed record Hook(string Verb, State State, string Value, string Call);

    /// <summary>Whether <c>state Name {</c> or <c>state Name in …</c> is next.</summary>
    internal static bool Ahead(Cursor cursor)
    {
        int k = cursor.Peek().Is("public") ? 1 : 0;
        return cursor.Peek(k).Is("state") && cursor.Peek(k + 1).IsWord && (cursor.Peek(k + 2).Is("{") || cursor.Peek(k + 2).Is("in"));
    }

    internal static StateItem Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("state");
        string name = cursor.Name();
        string? within = null;
        if (cursor.Accept("in"))
        {
            within = cursor.Name();
            while (cursor.Accept("."))
                within += "." + cursor.Name();
            if (!within.Contains('.'))
                throw cursor.Error($"state {name} is within a value of another state: 'state {name} in Screen.Playing {{ … }}'");
        }
        cursor.Expect("{");
        List<string> values = [];
        while (!cursor.Accept("}"))
        {
            string value = cursor.Name();
            if (value == None || values.Contains(value))
                throw cursor.Error(value == None ? $"state {name}: None is what a state is while it isn't there, choose another name" : $"state {name} has {value} twice");
            values.Add(value);
            if (!cursor.Accept(",") && !cursor.Peek().Is("}"))
                throw cursor.Error($"state {name} is a list of names: '{{ Menu, Playing }}'");
        }
        cursor.Accept(";");
        if (values.Count == 0)
            throw new XsError(cursor.Label, first.Line, $"state {name} needs a value, the first is what it starts in");
        return new StateItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, within, values) { Exported = exported };
    }

    /// <summary>The files with their states written out; as they are when there are none. What is wrong goes to <paramref name="problems"/>.</summary>
    public static List<(string Label, string Text)> With(List<(string Label, string Text)> files, List<XsError> problems)
    {
        if (!files.Any(f => f.Text.Contains("state ", StringComparison.Ordinal)))
            return files;
        XsFile[] read = [.. files.Select(f => FrameParser.ParseFile(f.Label, f.Text, []))];
        int game = Array.FindIndex(read, f => f.Items.OfType<FunctionItem>().Any(i => i.Name == "Frame"));
        StateItem[] items = [.. read.SelectMany(f => f.Items.OfType<StateItem>())];
        if (items.Length == 0)
            return files;
        if (game < 0)
        {
            problems.Add(new XsError(files[0].Label, items[0].Line, $"state {items[0].Name} changes at the top of Frame, and there is no 'void Frame()'"));
            return files;
        }

        var writer = new Writer(files, read, game, problems);
        return problems.Count > 0 ? files : writer.Write();
    }

    private sealed class Writer
    {
        private readonly List<(string Label, string Text)> _files;
        private readonly XsFile[] _read;
        private readonly int _game;
        private readonly List<XsError> _problems;
        private readonly List<State> _states = [];
        private readonly List<Hook> _hooks = [];
        private readonly SortedDictionary<string, string> _uses = new(StringComparer.Ordinal);

        public Writer(List<(string Label, string Text)> files, XsFile[] read, int game, List<XsError> problems)
        {
            (_files, _read, _game, _problems) = (files, read, game, problems);
            for (int f = 0; f < read.Length; f++)
                foreach (StateItem item in read[f].Items.OfType<StateItem>())
                {
                    if (_states.Exists(s => s.Name == item.Name))
                        problems.Add(new XsError(files[f].Label, item.Line, $"there is a state {item.Name} already, give this one another name"));
                    _states.Add(new State(item, files[f].Label, Uses(f), _states.Count));
                }
            foreach (State state in _states.Where(s => s.Item.Within is not null))
            {
                state.Within = Find(state.File, state.Item.Line, state.Item.Within!);
                for ((State Of, string Value)? up = state.Within; up is { } over; up = over.Of.Within)
                    if (over.Of == state)
                    {
                        problems.Add(new XsError(state.File, state.Item.Line, $"state {state.Name} is within itself"));
                        break;
                    }
            }
            for (int f = 0; f < read.Length; f++)
                foreach (FunctionItem function in read[f].Items.OfType<FunctionItem>())
                    foreach (XsAttribute verb in function.AttributeList.Where(a => a.Name is "Enter" or "Leave"))
                        if (Find(files[f].Label, verb.Line, verb.Value?.Trim() ?? "") is { } at)
                            _hooks.Add(new Hook(verb.Name, at.Of, at.Value, (Uses(f) is { } module ? module + "." : "") + function.Name));
        }

        /// <summary>What the game's file calls the module of file <paramref name="f"/>; null for its own.</summary>
        private string? Uses(int f)
        {
            if (f == _game)
                return null;
            string module = FrameProgram.Module(_read[f]).Name;
            if (!_uses.TryGetValue(module, out string? known))
                _uses[module] = known = $"_spineOf{_uses.Count}";
            return known;
        }

        private (State Of, string Value)? Find(string file, int line, string written)
        {
            string[] words = written.Split('.');
            State? state = words.Length < 2 ? null : _states.Find(s => s.Name == words[^2].Trim());
            string value = words[^1].Trim();
            if (state is not null && state.Item.Values.Contains(value))
                return (state, value);
            _problems.Add(new XsError(file, line, state is null ? $"'{written}' is no value of a state: write it as Screen.Playing" : $"state {state.Name} has no {value}: it has {string.Join(", ", state.Item.Values)}"));
            return null;
        }

        public List<(string Label, string Text)> Write()
        {
            // Outer states before those within them.
            State[] order = [.. _states.OrderBy(Depth).ThenBy(s => s.Number)];
            var made = new List<(string Label, string Text)>();
            for (int f = 0; f < _files.Count; f++)
            {
                string text = Edited(f);
                made.Add((_files[f].Label, f != _game ? text : text + Change(order)));
            }
            made.Add((Module, Source));
            return made;
        }

        private bool Steps => _read[_game].Items.OfType<FunctionItem>().Any(i => i.Name == "FixedStep");

        private static int Depth(State state) => state.Within is { } within ? 1 + Depth(within.Of) : 0;

        /// <summary>A file with its states as enums and singletons, the names it reads them by, and the change called from its lists; every line on its number.</summary>
        private string Edited(int f)
        {
            string text = _files[f].Text;
            var edits = new List<(int From, int To, string Text)>();
            foreach (StateItem item in _read[f].Items.OfType<StateItem>())
                edits.Add((item.At.Start, item.At.End, $"public enum {item.Name} {{ {string.Join(", ", item.Values)}, {None} }}; public singleton {item.Name}{Kept} "
                    + $"{{ {item.Name} now = {item.Name}.{None}; {item.Name} next = {item.Name}.{None}; {item.Name} last = {item.Name}.{None}; }}" + new string('\n', text[item.At.Start..item.At.End].Count(c => c == '\n'))));
            List<Token> tokens = Lexer.Read(text, _files[f].Label, []);
            for (int k = 0; k + 2 < tokens.Count; k++)
            {
                if (edits.Exists(e => tokens[k].Start >= e.From && tokens[k].Start < e.To && e.Text.StartsWith("public enum", StringComparison.Ordinal)))
                    continue;
                if (tokens[k].IsWord && tokens[k + 1].Is(".") && tokens[k + 2].Text is "now" or "next" or "last" && _states.Exists(s => s.Name == tokens[k].Text))
                    edits.Add((tokens[k].Start, tokens[k].End, tokens[k].Text + Kept));
                else if (tokens[k].Is(During) && tokens[k + 1].Is("("))
                    Belongs(f, tokens, k, edits);
                else if (tokens[k].Is("[") && tokens[k + 1].Text is "Enter" or "Leave" && tokens[k + 2].Is("("))
                    Public(tokens, k, edits);
            }
            if (f == _game)
            {
                foreach (FunctionItem list in _read[f].Items.OfType<FunctionItem>().Where(i => i.Name is "Frame" or "FixedStep"))
                    edits.Add(list.Name == "Frame" ? (list.Body.Start, list.Body.Start, " _spineChangeStates();") : (list.Body.End, list.Body.End, " _spineAwaitStates(); "));
                int top = _read[f].Items.Count > 0 && text.IndexOf("module ", StringComparison.Ordinal) is var m and >= 0 ? text.IndexOf(';', m) + 1 : 0;
                if (_uses.Count > 0)
                    edits.Add((top, top, " " + string.Concat(_uses.Select(u => $"using {u.Key} as {u.Value}; "))));
            }

            var built = new StringBuilder();
            int done = 0;
            foreach ((int from, int to, string with) in edits.OrderBy(e => e.From).ThenBy(e => e.To))
            {
                built.Append(text, done, from - done).Append(with);
                done = to;
            }
            return built.Append(text, done, text.Length - done).ToString();
        }

        /// <summary><c>During(Screen.Playing)</c>: the value's number, the same however the states are ordered.</summary>
        private void Belongs(int f, List<Token> tokens, int k, List<(int, int, string)> edits)
        {
            int to = k + 2;
            string written = "";
            for (; to < tokens.Count && !tokens[to].Is(")"); to++)
                written += tokens[to].Text;
            if (Find(_files[f].Label, tokens[k].Line, written) is { } at)
                edits.Add((tokens[k + 2].Start, tokens[to].Start, $"{Id(at.Of, at.Value)}u"));
        }

        /// <summary>An <c>[Enter]</c> list is the game's to call, so other modules' are public; the attribute itself has said all it has to.</summary>
        private static void Public(List<Token> tokens, int k, List<(int, int, string)> edits)
        {
            int close = k;
            while (close < tokens.Count && !tokens[close].Is("]"))
                close++;
            if (close + 1 >= tokens.Count)
                return;
            bool already = tokens[close + 1].Is("public") || tokens[close + 1].Is("[");
            edits.Add((tokens[k].Start, tokens[close].End, already ? "" : "public"));
        }

        private static uint Id(State state, string value) => $"{state.Name}.{value}".Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619u));

        /// <summary>The change itself, at the end of the game's file.</summary>
        private string Change(State[] order)
        {
            var text = new StringBuilder("\nsingleton _spineStateChange {");
            foreach (State s in order)
                text.Append($" {(s.Uses is null ? "" : s.Uses + ".")}{s.Name} to{s.Number}; bool turns{s.Number};");
            text.Append(" }\n");
            if (Steps)
                text.Append($"void _spineAwaitStates() {{ if ({string.Join(" || ", order.Select(s => $"{s.Row}.next != {s.Value(None)}"))}) {FrameClock.Singleton}.wait = true; }}\n");
            text.Append("void _spineChangeStates() {\n    if (_spinePlanStates()) {\n");
            foreach (State s in order.Reverse())
                foreach (string value in s.Item.Values)
                    foreach (Hook hook in _hooks.Where(h => h.Verb == "Leave" && h.State == s && h.Value == value))
                        text.Append($"        if (_spineStateChange.turns{s.Number} && {s.Row}.now == {s.Value(value)}) {hook.Call}();\n");
            text.Append("        _spineClearStates();\n        _spineTurnStates();\n");
            foreach (State s in order)
                foreach (string value in s.Item.Values)
                    foreach (Hook hook in _hooks.Where(h => h.Verb == "Enter" && h.State == s && h.Value == value))
                        text.Append($"        if (_spineStateChange.turns{s.Number} && {s.Row}.now == {s.Value(value)}) {hook.Call}();\n");
            text.Append("    }\n}\n");

            // What each state turns to: what was asked, its first when it was not there, nothing when what it is within is elsewhere.
            text.Append("bool _spinePlanStates() {\n    bool any = false;\n");
            if (Steps)
                text.Append($"    {FrameClock.Singleton}.wait = false;\n");
            foreach (State s in order)
            {
                string to = $"_spineStateChange.to{s.Number}", turns = $"_spineStateChange.turns{s.Number}", asked = $"{s.Row}.next != {s.Value(None)}", first = s.Value(s.Item.Values[0]);
                string there = s.Within is { } within ? $"_spineStateChange.to{within.Of.Number} == {within.Of.Value(within.Value)}" : "true";
                string over = s.Within is { } outer ? $"_spineStateChange.turns{outer.Of.Number}" : "false";
                text.Append($"    if (!({there})) {{ {to} = {s.Value(None)}; {turns} = {s.Row}.now != {s.Value(None)}; }}\n")
                    .Append($"    else {{ {turns} = {asked} || {s.Row}.now == {s.Value(None)} || {over}; if ({asked}) {to} = {s.Row}.next; else if ({turns}) {to} = {first}; else {to} = {s.Row}.now; }}\n")
                    .Append($"    if ({turns}) any = true;\n    {s.Row}.next = {s.Value(None)};\n");
            }
            text.Append("    return any;\n}\nvoid _spineTurnStates() {\n");
            foreach (State s in order)
                text.Append($"    if (_spineStateChange.turns{s.Number}) {{ {s.Row}.last = {s.Row}.now; {s.Row}.now = _spineStateChange.to{s.Number}; }}\n");
            text.Append($"}}\nvoid _spineClearStates(Entity e, in {During} d) {{\n");
            foreach (State s in order)
                foreach (string value in s.Item.Values)
                    text.Append($"    if (d.state == {Id(s, value)}u && _spineStateChange.turns{s.Number} && {s.Row}.now == {s.Value(value)}) cmd.Delete(e);\n");
            return text.Append("}\n").ToString();
        }
    }
}
