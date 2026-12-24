using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XSlang.Frames;

/// <summary>
/// Writes a program's motions out as what a game could have written with <c>engine.anim</c>: a constant for each motion, a function for each of its
/// tracks where the motion stood (its keys on their own lines), and at the end of the file one system for each component that motions move. What
/// is written for <c>anim.Play()</c> calls them all.
/// </summary>
internal static class MotionWriter
{
    private const string Library = "engine.anim", Anim = "_spineAnim", PlayAll = "_spinePlayMotions", Marks = "_spineMotionMarks", Move = "_spineMotionMove";

    /// <summary>A motion's track, its component's name, and the names of its function and of its place among the component's fields.</summary>
    private sealed record Placed(MotionItem Motion, MotionTrack Track, string Function);

    /// <summary>The files with their motions written out; as they are when there are none. What is wrong goes to <paramref name="problems"/>.</summary>
    public static List<(string Label, string Text)> With(List<(string Label, string Text)> files, List<XsError> problems)
    {
        if (!files.Any(f => f.Text.Contains("motion ", StringComparison.Ordinal)))
            return files;
        XsFile[] read = [.. files.Select(f => FrameParser.ParseFile(f.Label, f.Text, []))];
        MotionItem[][] motions = [.. read.Select(f => f.Items.OfType<MotionItem>().ToArray())];
        int first = Array.FindIndex(motions, m => m.Length > 0);
        if (first < 0)
            return files;
        string[] modules = [.. read.Select(f => FrameProgram.Module(f).Name)];
        if (!modules.Contains(Library))
        {
            problems.Add(new XsError(files[first].Label, motions[first][0].Line, $"a motion is played by {Library}: write 'using {Library} as anim;'"));
            return files;
        }

        var made = new List<(string Label, string Text)>();
        bool played = false;
        for (int f = 0; f < files.Count; f++)
        {
            string text = files[f].Text;
            List<(int From, int To, string Text)> edits = modules[f] == Library ? [] : Calls(text, files[f].Label);
            bool plays = edits.Count > 0;
            played |= plays;
            if (!plays && motions[f].Length == 0)
            {
                made.Add(files[f]);
                continue;
            }
            foreach (MotionItem motion in motions[f])
                edits.Add((motion.At.Start, motion.At.End, InPlace(motion, text)));
            var usings = new StringBuilder($" using {Library} as {Anim};");
            var end = new StringBuilder();
            if (motions[f].Length > 0)
                Systems(motions[f], end);
            if (plays)
                List(f, motions, modules, usings, end);
            int module = text.IndexOf("module ", StringComparison.Ordinal);
            int top = module >= 0 ? text.IndexOf(';', module) + 1 : 0;
            edits.Add((top, top, usings + " "));
            made.Add((files[f].Label, Edited(text, edits) + "\n" + end));
        }
        if (!played)
            problems.Add(new XsError(files[first].Label, motions[first][0].Line, "nothing plays the motions: call 'anim.Play();' in Frame or FixedStep"));
        return problems.Count > 0 ? files : made;
    }

    /// <summary>A file's calls of the library's <c>Play()</c>, each to be one of the list written for it.</summary>
    private static List<(int, int, string)> Calls(string text, string label)
    {
        List<Token> tokens = Lexer.Read(text, label, []);
        string? alias = null;
        bool bare = false;
        var calls = new List<(int, int, string)>();
        for (int k = 0; k + 3 < tokens.Count; k++)
        {
            if (tokens[k].Is("using") && tokens[k + 1].Is("engine") && tokens[k + 3].Is("anim"))
            {
                bool named = k + 5 < tokens.Count && tokens[k + 4].Is("as");
                alias = named ? tokens[k + 5].Text : alias;
                bare |= !named;
            }
            else if (alias is not null && tokens[k].Is(alias) && tokens[k + 1].Is(".") && tokens[k + 2].Is("Play") && tokens[k + 3].Is("("))
                calls.Add((tokens[k].Start, tokens[k + 2].End, PlayAll));
            else if (bare && tokens[k].Is("Play") && tokens[k + 1].Is("(") && tokens[k + 2].Is(")") && tokens[k + 3].Is(";") && !tokens[k - 1].Is("."))
                calls.Add((tokens[k].Start, tokens[k].End, PlayAll));
        }
        return calls;
    }

    internal static string Edited(string text, List<(int From, int To, string Text)> edits)
    {
        var built = new StringBuilder();
        int done = 0;
        foreach ((int from, int to, string with) in edits.OrderBy(e => e.From).ThenBy(e => e.To))
        {
            built.Append(text, done, from - done).Append(with);
            done = to;
        }
        return built.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>The motion's constant and its tracks' functions, with every value on the line it is written on, and as many lines as the motion had.</summary>
    private static string InPlace(MotionItem motion, string text)
    {
        var built = new StringBuilder();
        int line = motion.Line;
        void On(int wanted)
        {
            for (; line < wanted; line++)
                built.Append('\n');
        }

        uint flags = (motion.Loops ? 1u : 0u) | (motion.Beats ? 2u : 0u);
        built.Append($"{(motion.Exported ? "public " : "")}static const {Anim}.Motion {motion.Name} = {{ {Id(motion)}u, {FrameMotions.Written(motion.Length)}, {flags}u }};");
        for (int t = 0; t < motion.Tracks.Count; t++)
        {
            MotionTrack track = motion.Tracks[t];
            On(track.Line);
            built.Append($" void {Function(motion, t)}(float t, float weight, float left, inout {track.Component} c, inout float shown) {{ var a = c.{track.Field}; var b = a; float k = 0; ");
            string mix = track.Turns ? "mixedTurn" : "mixed";
            for (int i = 0; i < track.Keys.Count; i++)
            {
                MotionKey key = track.Keys[i];
                On(key.Line);
                // The value is worked out once, here, on its own line, whatever the time is.
                built.Append($"var v{i} = a; v{i} = {key.Value}; ");
            }
            built.Append(Choose(motion, track)).Append($"a = {Anim}.{mix}(a, b, k); c.{track.Field} = shown < 0 ? a : {Anim}.{mix}(c.{track.Field}, a, weight); shown = left; }}");
        }
        On(motion.Line + text[motion.At.Start..motion.At.End].Count(c => c == '\n'));
        return built.ToString();
    }

    /// <summary>The two keys the time is between and how far it is from one to the other.</summary>
    private static string Choose(MotionItem motion, MotionTrack track)
    {
        IReadOnlyList<MotionKey> keys = track.Keys;
        MotionKey first = keys[0], last = keys[^1];
        // Before its first key and after its last a loop is on its way from the last to the first.
        double gap = motion.Length - last.Time + first.Time;
        bool round = motion.Loops && gap > 0 && keys.Count > 1;
        var built = new StringBuilder();
        string Between(string from, string to, string passed, double span, MotionKey into) => $"{{ a = {from}; b = {to}; k = {Easing(into)}({passed} / {FrameMotions.Written(span)}); }} ";
        built.Append($"if (t < {FrameMotions.Written(first.Time)}) ");
        built.Append(round ? Between($"v{keys.Count - 1}", "v0", $"(t + {FrameMotions.Written(motion.Length - last.Time)})", gap, first) : "{ a = v0; b = v0; } ");
        for (int i = 1; i < keys.Count; i++)
            built.Append($"else if (t < {FrameMotions.Written(keys[i].Time)}) ")
                .Append(Between($"v{i - 1}", $"v{i}", $"(t - {FrameMotions.Written(keys[i - 1].Time)})", keys[i].Time - keys[i - 1].Time, keys[i]));
        built.Append("else ");
        return built.Append(round ? Between($"v{keys.Count - 1}", "v0", $"(t - {FrameMotions.Written(last.Time)})", gap, first) : $"{{ a = v{keys.Count - 1}; b = a; }} ").ToString();
    }

    private static string Easing(MotionKey key) => key.Easing switch
    {
        null or "linear" => $"{Anim}.easeLinear",
        "smooth" => $"{Anim}.easeSmooth",
        "in" => $"{Anim}.easeIn",
        "out" => $"{Anim}.easeOut",
        "over" => $"{Anim}.easeOver",
        "snap" => $"{Anim}.easeSnap",
        { } written => written,
    };

    /// <summary>What one system moves: a component of the entities that play, or of parts. Apart, so that no other entity costs anything.</summary>
    private static (string Component, bool Own) Moved(MotionTrack track) => (track.Component, track.Part is null);

    /// <summary>A system for each component the file's motions move, and one that carries out the marks.</summary>
    private static void Systems(MotionItem[] motions, StringBuilder end)
    {
        Placed[] all = [.. motions.SelectMany(m => m.Tracks.Select((t, i) => new Placed(m, t, Function(m, i))))];
        IGrouping<(string Component, bool Own), Placed>[] components = [.. all.GroupBy(p => Moved(p.Track))];
        for (int c = 0; c < components.Length; c++)
        {
            (string type, bool own) = components[c].Key;
            string[] fields = [.. components[c].Select(p => p.Track.Field).Distinct()];
            // What a layer's motion gives the entity's fields. shown[i] is how much is left of field i's difference, below 0 while no motion names it.
            end.Append($"void _spineMotionKeys{c}(uint motion, uint name, float t, float weight, float left, inout {type} c, inout float shown[{fields.Length}]) {{\n");
            foreach (IGrouping<MotionItem, Placed> motion in components[c].GroupBy(p => p.Motion))
            {
                end.Append($"    if (motion == {motion.Key.Name}.id) {{");
                foreach (Placed placed in motion)
                    end.Append($" {(own ? "" : $"if (name == {placed.Track.Part}) ")}{placed.Function}(t, weight, left, c, shown[{Array.IndexOf(fields, placed.Track.Field)}]);");
                end.Append(" }\n");
            }
            end.Append("}\n");
            end.Append($$"""
                void _spineMotionPose{{c}}(uint player, uint name, bool before, inout {{type}} c, inout float shown[{{fields.Length}}]) {
                    for (uint i = 0; i < {{fields.Length}}; i++) shown[i] = -1;
                    for (uint i = 0; i < {{Anim}}.Layers; i++) {
                        if (at<{{Anim}}.Player>(player)->layers[i].motion == 0) continue;
                        {{Anim}}.Layer l = at<{{Anim}}.Player>(player)->layers[i];
                        if (l.weight <= 0) continue;
                        float t = {{Anim}}.timeIn(l, before);
                        _spineMotionKeys{{c}}(l.motion, name, t, l.weight, l.left, c, shown);
                        if (l.with != 0 && l.length > 0) _spineMotionKeys{{c}}(l.with, name, t / l.length * l.withLength, l.weight * l.mix, l.left, c, shown);
                    }
                }
                public void {{Move}}{{c}}({{(own ? $"Entity on, in {Anim}.Player" : $"in {Anim}.Part part")}}, ref {{type}} c) {
                    {{(own ? "uint name = 0;" : "uint name = part.name; Entity on = part.player; if (on.id == ENTITY_NONE.id) return;")}}
                    if (at<{{Anim}}.Player>(on.id)->moves == 0) return;
                    {{type}} now = c;
                    float shown[{{fields.Length}}];
                    _spineMotionPose{{c}}(on.id, name, false, now, shown);
                    bool blends = false, any = false;
                    for (uint i = 0; i < {{fields.Length}}; i++) { blends = blends || shown[i] > 0; any = any || shown[i] >= 0; }
                    if (!any) return;
                    if (blends) {
                        {{type}} then = c;
                        float also[{{fields.Length}}];
                        _spineMotionPose{{c}}(on.id, name, true, then, also);

                """);
            for (int i = 0; i < fields.Length; i++)
            {
                string settled = components[c].First(p => p.Track.Field == fields[i]).Track.Turns ? "settledTurn" : "settled";
                end.Append($"        if (shown[{i}] > 0) now.{fields[i]} = {Anim}.{settled}(now.{fields[i]}, c.{fields[i]}, then.{fields[i]}, shown[{i}]);\n");
            }
            end.Append("    }\n    c = now;\n}\n");
        }

        MotionItem[] marked = [.. motions.Where(m => m.Marks.Count > 0)];
        if (marked.Length == 0)
            return;
        end.Append($"public void {Marks}(Entity self, in {Anim}.Player p) {{\n    if (p.moves == 0) return;\n    for (uint i = 0; i < {Anim}.Layers; i++) {{\n        {Anim}.Layer l = p.layers[i];\n");
        foreach (MotionItem motion in marked)
            foreach (MotionMark mark in motion.Marks)
                end.Append($"        if (l.motion == {motion.Name}.id && {Anim}.passes(l, {FrameMotions.Written(mark.Time)})) {{ {mark.Code} }}\n");
        end.Append("    }\n}\n");
    }

    /// <summary>What <c>anim.Play()</c> is in the file that calls it: time, then every file's poses, then their marks.</summary>
    private static void List(int file, MotionItem[][] motions, string[] modules, StringBuilder usings, StringBuilder end)
    {
        var poses = new StringBuilder();
        var marks = new StringBuilder();
        for (int f = 0; f < motions.Length; f++)
        {
            if (motions[f].Length == 0)
                continue;
            string at = "";
            if (f != file)
            {
                usings.Append($" using {modules[f]} as _spineMotionsOf{f};");
                at = $"_spineMotionsOf{f}.";
            }
            int components = motions[f].SelectMany(m => m.Tracks).Select(Moved).Distinct().Count();
            for (int c = 0; c < components; c++)
                poses.Append($" {at}{Move}{c}();");
            if (motions[f].Any(m => m.Marks.Count > 0))
                marks.Append($" {at}{Marks}();");
        }
        end.Append($"void {PlayAll}() {{ {Anim}.Advance();{poses}{marks} }}\n");
    }

    private static string Function(MotionItem motion, int track) => $"_spineTrack_{motion.Name}_{track}";

    /// <summary>The motion's number, the same however the motions are ordered: a saved player finds its motion again.</summary>
    private static uint Id(MotionItem motion) => motion.Name.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619u)) | 1u;
}
