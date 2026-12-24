using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XSlang.Frames;

/// <summary>
/// Writes a program's actions out as what a game could have written with <c>engine.actions</c>: the actions' numbers where each block stood, with the constants
/// of its keys on their own lines, and in the game's file one system at the top of <c>Frame</c> that says which blocks are listened to and, when
/// the program is new or was edited, fills the library's table.
/// </summary>
internal static class ActionWriter
{
    private const string Library = "engine.actions", Input = "engine.input", Actions = "_spineActions", Codes = "_spineInput", Set = "_spineSetActions", Bind = "_spineBind";
    /// <summary>What <c>engine.actions</c> has room for.</summary>
    private const int MostActions = 128, MostSets = 32, NameWords = 6;

    /// <summary>A block, the module it is in and the number of its first action.</summary>
    private sealed record Block(ActionsItem Item, int File, int Number, int First);

    /// <summary>The files with their actions written out; as they are when there are none. What is wrong goes to <paramref name="problems"/>.</summary>
    public static List<(string Label, string Text)> With(List<(string Label, string Text)> files, List<XsError> problems)
    {
        if (!files.Any(f => f.Text.Contains("actions ", StringComparison.Ordinal)))
            return files;
        XsFile[] read = [.. files.Select(f => FrameParser.ParseFile(f.Label, f.Text, []))];
        List<Block> blocks = [];
        int next = 0;
        for (int f = 0; f < read.Length; f++)
            foreach (ActionsItem item in read[f].Items.OfType<ActionsItem>())
            {
                blocks.Add(new Block(item, f, blocks.Count, next));
                next += item.Actions.Count;
            }
        if (blocks.Count == 0)
            return files;

        void Wrong(Block at, int line, string why) => problems.Add(new XsError(files[at.File].Label, line, why));
        string[] modules = [.. read.Select(f => FrameProgram.Module(f).Name)];
        int game = Array.FindIndex(read, f => f.Items.OfType<FunctionItem>().Any(i => i.Name == "Frame"));
        int library = Array.IndexOf(modules, Library), input = Array.IndexOf(modules, Input);
        Block first = blocks[0];
        if (library < 0 || input < 0)
            Wrong(first, first.Item.Line, $"actions are heard by {Library}: write 'using {Library} as actions;'");
        else if (game < 0)
            Wrong(first, first.Item.Line, $"actions {first.Item.Name} are listened to from Frame, and there is no 'void Frame()'");
        if (next > MostActions || blocks.Count > MostSets)
            Wrong(first, first.Item.Line, $"{next} actions in {blocks.Count} blocks: a game has {MostActions} in {MostSets} at most");
        foreach (Block block in blocks.Where(b => blocks.Exists(o => o.Number < b.Number && o.Item.Name == b.Item.Name)))
            Wrong(block, block.Item.Line, $"there are actions {block.Item.Name} already, give these another name");
        if (problems.Count > 0)
            return files;

        HashSet<string> keys = Constants(files[input]), others = Constants(files[library]);
        StateItem[] states = [.. read.SelectMany(f => f.Items.OfType<StateItem>())];
        foreach (Block block in blocks)
        {
            foreach (ActionLine action in block.Item.Actions)
                foreach (string key in action.Keys.SelectMany(k => k).Where(k => !(OfInput(k) ? keys : others).Contains(k)))
                    Wrong(block, action.Line, $"{action.Name}: there is no key {key}. Keys are named as in {Input} (KeyF, PadSouth), and others as in {Library} (MouseLeft, WheelUp, LeftStickUp, Ctrl)");
            foreach (string state in block.Item.Within.Where(w => Find(states, w) is null))
                Wrong(block, block.Item.Line, $"'{state}' is no value of a state: write it as Screen.Playing");
        }
        if (problems.Count > 0)
            return files;

        var uses = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string end = System(blocks, read, modules, states, game, uses);
        var made = new List<(string Label, string Text)>();
        for (int f = 0; f < files.Count; f++)
        {
            string text = files[f].Text;
            Block[] own = [.. blocks.Where(b => b.File == f)];
            if (own.Length == 0 && f != game)
            {
                made.Add(files[f]);
                continue;
            }
            List<(int From, int To, string Text)> edits = [.. own.Select(b => (b.Item.At.Start, b.Item.At.End, InPlace(b, text)))];
            if (f == game)
            {
                FunctionItem frame = read[f].Items.OfType<FunctionItem>().First(i => i.Name == "Frame");
                edits.Add((frame.Body.Start, frame.Body.Start, $" {Set}();"));
            }
            string usings = $" using {Library} as {Actions}; using {Input} as {Codes};" + (f == game ? string.Concat(uses.Select(u => $" using {u.Key} as {u.Value};")) : "");
            int module = text.IndexOf("module ", StringComparison.Ordinal), top = module >= 0 ? text.IndexOf(';', module) + 1 : 0;
            edits.Add((top, top, usings + " "));
            made.Add((files[f].Label, MotionWriter.Edited(text, edits) + (f == game ? "\n" + end : "")));
        }
        return made;
    }

    private static bool OfInput(string key) => key.StartsWith("Key", StringComparison.Ordinal) || key.StartsWith("Pad", StringComparison.Ordinal);

    /// <summary>The names a library gives as <c>public const uint A = 1, B = 2;</c>.</summary>
    private static HashSet<string> Constants((string Label, string Text) file)
    {
        List<Token> tokens = Lexer.Read(file.Text, file.Label, []);
        HashSet<string> names = [];
        for (int k = 0; k + 3 < tokens.Count; k++)
            if (tokens[k].Is("public") && tokens[k + 1].Is("const") && tokens[k + 2].Is("uint"))
                for (k += 3; k < tokens.Count && !tokens[k].Is(";"); k++)
                    if (tokens[k].IsWord && tokens[k + 1].Is("="))
                        names.Add(tokens[k].Text);
        return names;
    }

    /// <summary>The block as a type whose constants are the actions' numbers (an enum's would each need uint(…) around them), and each action's binds as constants on its own line.</summary>
    private static string InPlace(Block block, string text)
    {
        ActionsItem item = block.Item;
        var built = new StringBuilder($"public struct {item.Name} {{ {string.Concat(item.Actions.Select((a, i) => $"public static const uint {a.Name} = {block.First + i}; "))}}};");
        int line = item.Line;
        for (int a = 0; a < item.Actions.Count; a++)
        {
            for (; line < item.Actions[a].Line; line++)
                built.Append('\n');
            for (int k = 0; k < item.Actions[a].Keys.Count; k++)
                built.Append($" public static const uint {Name(block.First + a, k)} = {Written(item.Actions[a].Keys[k])};");
        }
        for (int last = item.Line + text[item.At.Start..item.At.End].Count(c => c == '\n'); line < last; line++)
            built.Append('\n');
        return built.ToString();
    }

    private static string Name(int action, int bind) => $"{Bind}{action}_{bind}";

    /// <summary>A bind in one word, as <c>engine.actions</c> has it: the key that sets it off, the last, and up to two held with it.</summary>
    private static string Written(IReadOnlyList<string> keys)
    {
        string Code(string key) => key.StartsWith("Pad", StringComparison.Ordinal) ? $"({Codes}.PressPad + {Codes}.{key})" : OfInput(key) ? $"{Codes}.{key}" : $"{Actions}.{key}";
        return string.Join(" | ", keys.Reverse().Select((key, i) => i == 0 ? Code(key) : $"({Code(key)} << {i * 11})"));
    }

    /// <summary>The system at the top of <c>Frame</c>.</summary>
    private static string System(List<Block> blocks, XsFile[] read, string[] modules, StateItem[] states, int game, SortedDictionary<string, string> uses)
    {
        string Of(int file)
        {
            if (file == game)
                return "";
            if (!uses.TryGetValue(modules[file], out string? known))
                uses[modules[file]] = known = $"_spineActs{uses.Count}";
            return known + ".";
        }

        var text = new StringBuilder($"void {Set}() {{\n    uint sets = 0;\n");
        foreach (Block block in blocks)
        {
            string when = string.Join(" || ", block.Item.Within.Select(w =>
            {
                StateItem state = Find(states, w)!.Value.State;
                string of = Of(Array.FindIndex(read, f => f.Items.Contains(state)));
                return $"{of}{state.Name}.now == {of}{state.Name}.{Last(w)}";
            }));
            text.Append($"    {(when.Length > 0 ? $"if ({when}) " : "")}sets |= {1u << block.Number}u;\n");
        }
        var fill = new StringBuilder();
        foreach (Block block in blocks)
        {
            uint together = blocks.Where(o => o == block || Together(states, block.Item.Within, o.Item.Within)).Aggregate(0u, (bits, o) => bits | 1u << o.Number);
            fill.Append($"    {Actions}.defineSet({block.Number}u, {together}u, {Packed(block.Item.Name)});\n");
            for (int a = 0; a < block.Item.Actions.Count; a++)
            {
                ActionLine action = block.Item.Actions[a];
                string binds = string.Join(", ", Enumerable.Range(0, FrameActions.Binds).Select(k => k < action.Keys.Count ? Of(block.File) + Name(block.First + a, k) : "0"));
                fill.Append($"    {Actions}.define({block.First + a}u, {block.Number}u, {Hash($"{block.Item.Name}.{action.Name}")}u, uint3({binds}), {Packed(action.Name)});\n");
            }
        }
        string all = string.Concat(blocks.Select(b => $"{b.Item.Name}:{string.Join(";", b.Item.Actions.Select(a => a.Name + "=" + string.Join(",", a.Keys.Select(k => string.Join("+", k)))))}|{string.Join(",", b.Item.Within)}\n"));
        Block end = blocks[^1];
        text.Append($"    {Actions}.Table.sets = sets;\n    if ({Actions}.Table.made == {Hash(all)}u) return;\n").Append(fill)
            .Append($"    {Actions}.defined({Hash(all)}u, {end.First + end.Item.Actions.Count}u, {blocks.Count}u);\n}}\n");
        return text.ToString();
    }

    private static string Last(string written) => written[(written.LastIndexOf('.') + 1)..];

    /// <summary>The state and value that <paramref name="written"/> (<c>Screen.Playing</c>, or <c>launcher.Screen.Playing</c>) means.</summary>
    private static (StateItem State, string Value)? Find(StateItem[] states, string written)
    {
        string[] words = written.Split('.');
        StateItem? state = words.Length < 2 ? null : Array.Find(states, s => s.Name == words[^2]);
        return state is not null && state.Values.Contains(words[^1]) ? (state, words[^1]) : null;
    }

    /// <summary>Whether two blocks can be listened to at once: not when each needs another value of the same state.</summary>
    private static bool Together(StateItem[] states, IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        Dictionary<string, string> Needs(string within)
        {
            Dictionary<string, string> needs = [];
            for (string? up = within; up is not null && Find(states, up) is { } at && needs.TryAdd(at.State.Name, at.Value); up = at.State.Within) { }
            return needs;
        }
        return a.Count == 0 || b.Count == 0 || a.Any(x => b.Any(y =>
        {
            Dictionary<string, string> of = Needs(x);
            return Needs(y).All(n => !of.TryGetValue(n.Key, out string? value) || value == n.Value);
        }));
    }

    /// <summary>A name as a player reads it, <c>StrikeLeft</c> as "Strike left", four letters a word.</summary>
    private static string Packed(string name)
    {
        var shown = new StringBuilder();
        for (int i = 0; i < name.Length && shown.Length < NameWords * 4; i++)
        {
            bool starts = i > 0 && (char.IsUpper(name[i]) && (!char.IsUpper(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1])) || char.IsDigit(name[i]) && !char.IsDigit(name[i - 1]));
            shown.Append(starts ? " " : "").Append(starts && !(i + 1 < name.Length && char.IsUpper(name[i + 1])) ? char.ToLowerInvariant(name[i]) : name[i]);
        }
        uint[] words = new uint[NameWords];
        for (int i = 0; i < Math.Min(shown.Length, NameWords * 4); i++)
            words[i / 4] |= (uint)(byte)shown[i] << i % 4 * 8;
        return string.Join(", ", words.Chunk(3).Select(w => $"uint3({string.Join(", ", w.Select(x => x.ToString(CultureInfo.InvariantCulture)))})"));
    }

    private static uint Hash(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619u));
}
