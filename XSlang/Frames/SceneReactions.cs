using System.Text;
using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// Lowers reactive blocks (<c>when</c>, <c>always</c>, <c>on</c>) inside <c>scene</c> entities and <c>prefab</c>s
/// into ordinary XSlang systems backed by <c>engine.react</c> (Docs/xslang/reactive-ui.md §6).
/// </summary>
public static partial class SceneReactions
{
    private const string ReactAlias = "_react";

    private sealed record ReactAssign(string Target, string Op, string Value, string? Motion, bool Flash, int Line);
    private sealed record ReactStmt(string Text, int Line);

    private sealed class DrivenField(string target, int lane)
    {
        public string Target { get; } = target;
        public int Lane { get; } = lane;
        public List<string> Motions { get; } = [];
        public int MotionId(string? motion)
        {
            if (motion is null) return 0;
            int idx = Motions.IndexOf(motion);
            if (idx >= 0) return idx + 1;
            Motions.Add(motion);
            return Motions.Count;
        }
    }

    private sealed class TargetInfo(int ownerId, bool isPrefab, string ownerName, IReadOnlyList<ReactionBlock> blocks, int line)
    {
        public int OwnerId { get; } = ownerId;
        public bool IsPrefab { get; } = isPrefab;
        public string OwnerName { get; } = ownerName;
        public IReadOnlyList<ReactionBlock> Blocks { get; } = blocks;
        public int Line { get; } = line;
        public List<DrivenField> Fields { get; } = [];
        public Dictionary<string, DrivenField> ByTarget { get; } = new(StringComparer.Ordinal);
        public DrivenField Ensure(string target)
        {
            if (ByTarget.TryGetValue(target, out DrivenField? found)) return found;
            var df = new DrivenField(target, Fields.Count);
            Fields.Add(df);
            ByTarget[target] = df;
            return df;
        }
    }

    public static (string Text, List<XsError> Problems) LowerFile(string label, string text)
    {
        if (!text.Contains("when", StringComparison.Ordinal)
            && !text.Contains("always", StringComparison.Ordinal)
            && !text.Contains("on ", StringComparison.Ordinal)
            && !text.Contains("each letter", StringComparison.Ordinal))
            return (text, []);

        XsFile file;
        try { file = FrameParser.ParseFile(label, text, []); }
        catch { return (text, []); }

        var problems = new List<XsError>();
        var blanks = new List<Span>();
        var appended = new StringBuilder();
        var reactCalls = new List<string>();
        bool hasAny = false;

        var moduleAliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match um in UsingAliasLine().Matches(text))
            moduleAliases.Add(um.Groups[1].Value);

        string reactAlias = ReactAlias;
        Match existingUsing = ExistingReactUsing().Match(text);
        if (existingUsing.Success)
            reactAlias = existingUsing.Groups[1].Success ? existingUsing.Groups[1].Value : "";
        string prefix = reactAlias.Length > 0 ? $"{reactAlias}." : "";

        foreach (SceneBlockItem scene in file.Items.OfType<SceneBlockItem>())
        {
            var targets = new List<TargetInfo>();
            int num = 0;
            foreach (SceneNode node in scene.Nodes)
            {
                if (node.Reactions is { Count: > 0 } rx)
                {
                    var blocks = rx.Where(b => b.Kind != "each").ToList();
                    if (blocks.Count > 0) targets.Add(new TargetInfo(num, false, scene.Name, blocks, node.Line));
                }
                num++;
            }
            if (targets.Count == 0) continue;
            hasAny = true;
            EmitScene(scene, targets, appended, reactCalls, label, problems, prefix, moduleAliases);
        }

        foreach (PrefabItem prefab in file.Items.OfType<PrefabItem>())
        {
            if (prefab.Reactions is not { Count: > 0 } rx) continue;
            foreach (ReactionBlock b in rx) blanks.Add(b.At);
            var blocks = rx.Where(b => b.Kind != "each").ToList();
            if (blocks.Count == 0) continue;
            hasAny = true;
            EmitPrefab(prefab, new TargetInfo(0, true, prefab.Name, blocks, prefab.Line), appended, reactCalls, label, problems, prefix, moduleAliases);
        }

        if (!hasAny || problems.Count > 0) return (text, problems);

        char[] chars = text.ToCharArray();
        foreach (Span s in blanks)
            for (int i = s.Start; i < s.End && i < chars.Length; i++)
                if (chars[i] != '\n' && chars[i] != '\r') chars[i] = ' ';
        string result = new(chars);

        if (!existingUsing.Success)
        {
            Match mod = ModuleLine().Match(result);
            if (mod.Success)
                result = result.Insert(mod.Index + mod.Length, $" using engine.react as {ReactAlias};");
        }

        return ($"{result}{appended}\npublic void React() {{ {string.Join(" ", reactCalls.Select(c => $"{c}();"))} }}\n", problems);
    }

    internal static string? MotionComponentFor(IReadOnlyList<ReactionBlock>? blocks, bool isPrefab, string fileText = "")
    {
        if (blocks is null || blocks.Count == 0) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ReactionBlock b in blocks)
        {
            if (b.Kind == "each") continue;
            foreach (object item in ParseBody(b.Body, b.Line, b.Kind == "on"))
                if (item is ReactAssign a) seen.Add(a.Target);
        }
        if (seen.Count == 0) return null;
        Match existingUsing = ExistingReactUsing().Match(fileText);
        string reactAlias = existingUsing.Success ? (existingUsing.Groups[1].Success ? existingUsing.Groups[1].Value : "") : ReactAlias;
        string pfx = reactAlias.Length > 0 ? $"{reactAlias}." : "";
        string kind = isPrefab ? $"{pfx}PrefabMotions" : $"{pfx}Motions";
        return seen.Count <= 4 ? $"{kind}4" : $"{kind}16";
    }

    private static void EmitScene(SceneBlockItem scene, List<TargetInfo> targets, StringBuilder sb, List<string> calls,
        string label, List<XsError> problems, string pfx, HashSet<string> aliases)
    {
        int maxFields = 0;
        var eventTypes = new List<string>();
        foreach (TargetInfo t in targets)
        {
            CollectFields(t, label, problems);
            maxFields = Math.Max(maxFields, t.Fields.Count);
            foreach (ReactionBlock b in t.Blocks.Where(x => x.Kind == "on"))
                if (!eventTypes.Contains(b.Header!)) eventTypes.Add(b.Header!);
        }
        if (maxFields > 16) return;
        string motComp = maxFields <= 4 ? $"{pfx}Motions4" : $"{pfx}Motions16";
        string nodeComp = $"{SceneBlocks.NumberPrefix}{scene.Name}";
        uint shape = scene.Shape;

        foreach (string ev in eventTypes)
        {
            string sys = $"_on_{scene.Name}_{ev.Replace('.', '_')}";
            calls.Add(sys);
            sb.Append($"\nvoid {sys}(Entity self, in {nodeComp} _n, {ev}[] events) {{ if (_n.shape != {shape}u) return; switch (_n.number) {{");
            foreach (TargetInfo t in targets)
            {
                var onBlocks = t.Blocks.Where(b => b.Kind == "on" && b.Header == ev).ToList();
                if (onBlocks.Count == 0) continue;
                sb.Append($" case {t.OwnerId}u: {{ {ev} event = events[0];");
                if (t.Fields.Count > 0) sb.Append($" {motComp}* _rm = at<{motComp}>(self);");
                EmitInitBases(sb, t, "_rm", pfx, aliases);
                EmitOnBlocks(sb, t, onBlocks, "_rm", pfx, aliases);
                sb.Append(" break; }");
            }
            sb.Append(" default: break; } }");
        }

        if (targets.Any(t => t.Blocks.Any(b => b.Kind is "when" or "always")))
        {
            string sys = $"_react_{scene.Name}";
            calls.Add(sys);
            sb.Append($"\nvoid {sys}(Entity self, in {nodeComp} _n) {{ if (_n.shape != {shape}u) return; switch (_n.number) {{");
            foreach (TargetInfo t in targets)
            {
                var whenBlocks = t.Blocks.Where(b => b.Kind is "when" or "always").ToList();
                if (whenBlocks.Count == 0) continue;
                sb.Append($" case {t.OwnerId}u: {{");
                if (t.Fields.Count > 0) sb.Append($" {motComp}* _rm = at<{motComp}>(self);");
                EmitInitBases(sb, t, "_rm", pfx, aliases);
                EmitWhenBlocks(sb, t, whenBlocks, "_rm", pfx, aliases);
                sb.Append(" break; }");
            }
            sb.Append(" default: break; } }");
        }
    }

    private static void EmitPrefab(PrefabItem prefab, TargetInfo t, StringBuilder sb, List<string> calls,
        string label, List<XsError> problems, string pfx, HashSet<string> aliases)
    {
        CollectFields(t, label, problems);
        if (t.Fields.Count > 16) return;
        string motComp = t.Fields.Count <= 4 ? $"{pfx}PrefabMotions4" : $"{pfx}PrefabMotions16";
        var eventTypes = t.Blocks.Where(b => b.Kind == "on").Select(b => b.Header!).Distinct().ToList();

        foreach (string ev in eventTypes)
        {
            string sys = $"_on_{prefab.Name}_{ev.Replace('.', '_')}";
            calls.Add(sys);
            sb.Append($"\nvoid {sys}(Entity self, {prefab.Name}, {ev}[] events) {{ {ev} event = events[0];");
            if (t.Fields.Count > 0) sb.Append($" {motComp}* _rm = at<{motComp}>(self);");
            EmitInitBases(sb, t, "_rm", pfx, aliases);
            EmitOnBlocks(sb, t, t.Blocks.Where(b => b.Kind == "on" && b.Header == ev).ToList(), "_rm", pfx, aliases);
            sb.Append(" }");
        }

        var whenBlocks = t.Blocks.Where(b => b.Kind is "when" or "always").ToList();
        if (whenBlocks.Count > 0)
        {
            string sys = $"_react_{prefab.Name}";
            calls.Add(sys);
            sb.Append($"\nvoid {sys}(Entity self, {prefab.Name}) {{");
            if (t.Fields.Count > 0) sb.Append($" {motComp}* _rm = at<{motComp}>(self);");
            EmitInitBases(sb, t, "_rm", pfx, aliases);
            EmitWhenBlocks(sb, t, whenBlocks, "_rm", pfx, aliases);
            sb.Append(" }");
        }
    }

    private static void CollectFields(TargetInfo t, string label, List<XsError> problems)
    {
        foreach (ReactionBlock b in t.Blocks)
            foreach (object item in ParseBody(b.Body, b.Line, b.Kind == "on"))
                if (item is ReactAssign a) t.Ensure(a.Target).MotionId(a.Motion);
        if (t.Fields.Count > 16)
            problems.Add(new XsError(label, t.Line, $"{t.OwnerName}: more than 16 driven fields ({t.Fields.Count})"));
    }

    private static void EmitInitBases(StringBuilder sb, TargetInfo t, string rm, string pfx, HashSet<string> aliases)
    {
        if (t.Fields.Count == 0) return;
        uint hash = 2166136261u;
        foreach (DrivenField f in t.Fields)
            foreach (char c in f.Target) hash = unchecked((hash ^ c) * 16777619u);
        sb.Append($" if ({rm}->made == 0u || {rm}->hash != {hash}u) {{");
        foreach (DrivenField f in t.Fields)
        {
            sb.Append($" {rm}->lanes[{f.Lane}].base = {pfx}wide({ReadExpr(f.Target, aliases)});");
            sb.Append($" {rm}->lanes[{f.Lane}].speed = float4(0.0, 0.0, 0.0, 0.0);");
        }
        sb.Append($" {rm}->made = 1u; {rm}->hash = {hash}u; }}");
    }

    private static void EmitOnBlocks(StringBuilder sb, TargetInfo t, List<ReactionBlock> blocks, string rm, string pfx, HashSet<string> aliases)
    {
        foreach (ReactionBlock b in blocks)
            foreach (object item in ParseBody(b.Body, b.Line, true))
            {
                if (item is ReactStmt s) { sb.Append(' ').Append(s.Text).Append(';'); continue; }
                var a = (ReactAssign)item;
                DrivenField df = t.ByTarget[a.Target];
                if (a.Flash) sb.Append($" {{ float4 _fv = {pfx}wide({a.Value}); {WriteExpr(a.Target, "_fv", pfx, aliases)}; }}");
                else if (a.Op == "+=") sb.Append($" {rm}->lanes[{df.Lane}].base += {pfx}wide({a.Value});");
                else sb.Append($" {rm}->lanes[{df.Lane}].base = {pfx}wide({a.Value});");
            }
    }

    private static void EmitWhenBlocks(StringBuilder sb, TargetInfo t, List<ReactionBlock> blocks, string rm, string pfx, HashSet<string> aliases)
    {
        foreach (DrivenField f in t.Fields)
            sb.Append($" float4 _t{f.Lane} = {rm}->lanes[{f.Lane}].base; uint _m{f.Lane} = {(f.Motions.Count > 0 ? 1 : 0)}u;");
        foreach (ReactionBlock b in blocks)
        {
            string cond = b.Kind == "always" ? "true" : BareName().IsMatch(b.Header!.Trim()) ? $"{b.Header!.Trim()}(self)" : b.Header!.Trim();
            sb.Append($" if ({cond}) {{");
            foreach (object item in ParseBody(b.Body, b.Line, false))
            {
                if (item is not ReactAssign a) continue;
                DrivenField df = t.ByTarget[a.Target];
                sb.Append($" _t{df.Lane} = {pfx}wide({a.Value}); _m{df.Lane} = {df.MotionId(a.Motion)}u;");
            }
            sb.Append(" }");
        }
        foreach (DrivenField f in t.Fields)
        {
            if (f.Motions.Count == 0) { sb.Append($" {WriteExpr(f.Target, $"_t{f.Lane}", pfx, aliases)};"); continue; }
            sb.Append($" {{ {pfx}Drive _d = {{ {pfx}wide({ReadExpr(f.Target, aliases)}), {rm}->lanes[{f.Lane}].speed, _t{f.Lane}, dt }}; switch (_m{f.Lane}) {{");
            for (int m = 0; m < f.Motions.Count; m++)
                sb.Append($" case {m + 1}u: {FormatMotionCall(f.Motions[m], "_d", pfx)}; break;");
            sb.Append($" default: _d.value = _d.target; _d.speed = float4(0.0, 0.0, 0.0, 0.0); break; }} {WriteExpr(f.Target, "_d.value", pfx, aliases)}; {rm}->lanes[{f.Lane}].speed = _d.speed; }}");
        }
    }

    private static (string Comp, string Field) SplitTarget(string target, HashSet<string> aliases)
    {
        int dot = target.IndexOf('.');
        string first = target[..dot];
        if (aliases.Contains(first))
        {
            int nextDot = target.IndexOf('.', dot + 1);
            if (nextDot >= 0) return (target[..nextDot], target[(nextDot + 1)..]);
        }
        return (first, target[(dot + 1)..]);
    }

    private static string ReadExpr(string target, HashSet<string> aliases)
    {
        (string comp, string field) = SplitTarget(target, aliases);
        return $"at<{comp}>(self)->{field}";
    }

    private static string WriteExpr(string target, string float4Var, string pfx, HashSet<string> aliases)
    {
        (string comp, string field) = SplitTarget(target, aliases);
        return $"{pfx}narrow(at<{comp}>(self)->{field}, {float4Var})";
    }

    private static string FormatMotionCall(string motion, string driveVar, string pfx)
    {
        int paren = motion.IndexOf('(');
        if (paren < 0) return $"{motion}({driveVar})";
        string name = motion[..paren].Trim();
        string args = motion[(paren + 1)..motion.LastIndexOf(')')].Trim();
        if (name is "spring" or "ease" && !name.Contains('.')) name = $"{pfx}{name}";
        return string.IsNullOrEmpty(args) ? $"{name}({driveVar})" : $"{name}({driveVar}, {args})";
    }

    private static List<object> ParseBody(string body, int startLine, bool isOn)
    {
        var items = new List<object>();
        foreach (string raw in body.Split(';'))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            Match m = AssignLine().Match(s);
            if (m.Success)
            {
                string rhs = m.Groups[4].Value.Trim();
                string? motion = null;
                int colon = FindTopLevelColon(rhs);
                if (colon >= 0) { motion = rhs[(colon + 1)..].Trim(); rhs = rhs[..colon].Trim(); }
                items.Add(new ReactAssign(m.Groups[2].Value, m.Groups[3].Value, rhs, motion, m.Groups[1].Success, startLine));
            }
            else if (isOn) items.Add(new ReactStmt(s, startLine));
        }
        return items;
    }

    private static int FindTopLevelColon(string s)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            else if (depth == 0 && s[i] == ':' && (i + 1 >= s.Length || s[i + 1] != ':')) return i;
        }
        return -1;
    }

    [GeneratedRegex(@"using\s+[A-Za-z0-9_.]+\s+as\s+([A-Za-z_][A-Za-z0-9_]*)\s*;")]
    private static partial Regex UsingAliasLine();

    [GeneratedRegex(@"using\s+engine\.react(?:\s+as\s+([A-Za-z_][A-Za-z0-9_]*))?\s*;")]
    private static partial Regex ExistingReactUsing();

    [GeneratedRegex(@"module\s+[A-Za-z0-9_.]+\s*;")]
    private static partial Regex ModuleLine();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.]*$")]
    private static partial Regex BareName();

    [GeneratedRegex(@"^(flash\s+)?([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+)\s*(\+?=)\s*(.+)$")]
    private static partial Regex AssignLine();
}
