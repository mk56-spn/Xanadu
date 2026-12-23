using System.Text;
using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// Discovers rich-text effect functions (<c>public void name(inout Letter|Ink|Under x, float amount [, params...])</c>)
/// across all modules and generates the dispatch table replacing <c>engine/rich/dispatch.xs</c>.
/// Only effects actually named in the program's string literals (plus <c>pop</c>) are emitted into the switches.
/// </summary>
public static partial class RichEffects
{
    private const string DispatchModule = "engine.rich.dispatch";
    private const string RichModule = "engine.rich.rich";
    private const int MaxParams = 6;

    private enum EffectKind { Letter = 1, Ink = 2, Under = 4 }
    private enum ParamKind { Float = 0, Uint = 1, Colour = 2 }

    private sealed record EffectParam(string Name, ParamKind Kind, string DefaultExpr);
    private sealed record EffectDef(string Name, EffectKind Kind, FrameModule Module, string FuncName, IReadOnlyList<EffectParam> Params, int Line);

    /// <summary>Fnv-1a lower-case hash matching <c>engine/rich/markup.xs</c> (<c>nameHash</c>).</summary>
    public static uint NameHash(string name)
    {
        uint h = 0x811C9DC5u;
        int count = Math.Min(name.Length, 32);
        for (int i = 0; i < count; i++)
        {
            char c = name[i];
            if (c is >= 'A' and <= 'Z') c = (char)(c + 32);
            h = unchecked((h ^ c) * 16777619u);
        }
        return h;
    }

    /// <summary>
    /// Scans <paramref name="program"/> for rich-text effects and returns updated file texts with the generated
    /// <c>engine.rich.dispatch</c> module, or null if the program doesn't use <c>engine.rich.dispatch</c>.
    /// </summary>
    public static (List<(string Label, string Text)>? Files, List<XsError> Problems) Added(
        FrameProgram program,
        IReadOnlyList<(string Label, string Text)> files)
    {
        FrameModule? dispatch = program.Modules.FirstOrDefault(m => m.Name == DispatchModule);
        if (dispatch is null)
            return (null, []);

        var problems = new List<XsError>();
        var defs = new List<EffectDef>();
        var seen = new Dictionary<(string Name, EffectKind Kind), EffectDef>();

        foreach (FrameModule module in program.Modules)
        {
            foreach (FunctionItem fn in module.File.Items.OfType<FunctionItem>())
            {
                if (!fn.Exported || fn.Return != "void") continue;
                if (TryParseEffect(module, fn, out EffectDef? def, out string? error))
                {
                    if (def is null) continue;
                    var key = (def.Name.ToLowerInvariant(), def.Kind);
                    if (seen.TryGetValue(key, out EffectDef? existing))
                    {
                        problems.Add(new XsError(module.File.Label, def.Line,
                            $"effect '{def.Name}' ({def.Kind}) is defined in both {existing.Module.Name} and {module.Name}"));
                        continue;
                    }
                    seen[key] = def;
                    defs.Add(def);
                }
                else if (error is not null)
                    problems.Add(new XsError(module.File.Label, fn.Line, error));
            }
        }

        if (problems.Count > 0)
            return (null, problems);

        HashSet<string> usedNames = CollectNamedTags(files);
        usedNames.Add("pop"); // default reveal

        // Group active effects by lowercase name.
        var active = defs.Where(d => usedNames.Contains(d.Name.ToLowerInvariant())).ToList();
        var byName = active.GroupBy(d => d.Name.ToLowerInvariant(), StringComparer.Ordinal).ToList();

        // Assign aliases for any external modules defining an active effect.
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        int aliasIndex = 0;
        var sb = new StringBuilder();
        sb.AppendLine($"module {DispatchModule};");
        sb.AppendLine("using engine.rich.glyphs;");
        foreach (EffectDef def in active)
        {
            if (def.Module.Name is "engine.rich.effects" or "engine.rich.glyphs") continue;
            if (!aliases.ContainsKey(def.Module.Name))
            {
                string alias = $"_rfx{aliasIndex++}";
                aliases[def.Module.Name] = alias;
                sb.AppendLine($"using {def.Module.Name} as {alias};");
            }
        }
        sb.AppendLine();

        string CallTarget(EffectDef def) =>
            aliases.TryGetValue(def.Module.Name, out string? alias) ? $"{alias}.{def.FuncName}"
            : def.Module.Name == "engine.rich.effects" ? def.FuncName
            : def.FuncName;

        // Need engine.rich.effects imported if any active effect is from it.
        if (active.Any(d => d.Module.Name == "engine.rich.effects"))
            sb.Insert(sb.ToString().IndexOf("using engine.rich.glyphs;", StringComparison.Ordinal),
                "using engine.rich.effects;\n");

        // _richIsEffect
        sb.AppendLine("public bool _richIsEffect(uint id)");
        sb.AppendLine("{");
        if (byName.Count > 0)
        {
            sb.AppendLine("    switch (id) {");
            foreach (var g in byName)
                sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: // {g.Key}");
            sb.AppendLine("            return true;");
            sb.AppendLine("        default: return false;");
            sb.AppendLine("    }");
        }
        else sb.AppendLine("    return false;");
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectKinds
        sb.AppendLine("public uint _richEffectKinds(uint id)");
        sb.AppendLine("{");
        if (byName.Count > 0)
        {
            sb.AppendLine("    switch (id) {");
            foreach (var g in byName)
            {
                int mask = g.Aggregate(0, (acc, d) => acc | (int)d.Kind);
                sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: return {mask}u; // {g.Key}");
            }
            sb.AppendLine("        default: return 0u;");
            sb.AppendLine("    }");
        }
        else sb.AppendLine("    return 0u;");
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectDefaults
        sb.AppendLine("public void _richEffectDefaults(uint id, out uint args[6])");
        sb.AppendLine("{");
        sb.AppendLine("    args[0] = 0u; args[1] = 0u; args[2] = 0u; args[3] = 0u; args[4] = 0u; args[5] = 0u;");
        var withDefaults = byName.Where(g => g.First().Params.Any(p => p.DefaultExpr != "0" && p.DefaultExpr != "0.0" && p.DefaultExpr != "0u")).ToList();
        if (withDefaults.Count > 0)
        {
            sb.AppendLine("    switch (id) {");
            foreach (var g in withDefaults)
            {
                EffectDef primary = g.First();
                sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: {{ // {g.Key}");
                for (int i = 0; i < primary.Params.Count; i++)
                {
                    EffectParam p = primary.Params[i];
                    string encoded = EncodeDefault(p);
                    sb.AppendLine($"            args[{i}] = {encoded};");
                }
                sb.AppendLine("            break; }");
            }
            sb.AppendLine("        default: break;");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectParam: keyHash == 0 means positional slot 0. Returns slot (0..5) or 6 if unknown; kind 0=float,1=uint,2=colour.
        sb.AppendLine("public uint _richEffectParam(uint id, uint keyHash, out uint kind)");
        sb.AppendLine("{");
        sb.AppendLine("    kind = 0u;");
        var withParams = byName.Where(g => g.First().Params.Count > 0).ToList();
        if (withParams.Count > 0)
        {
            sb.AppendLine("    switch (id) {");
            foreach (var g in withParams)
            {
                EffectDef primary = g.First();
                sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: {{ // {g.Key}");
                for (int i = 0; i < primary.Params.Count; i++)
                {
                    EffectParam p = primary.Params[i];
                    string cond = i == 0
                        ? $"keyHash == 0u || keyHash == 0x{NameHash(p.Name):X8}u"
                        : $"keyHash == 0x{NameHash(p.Name):X8}u";
                    sb.AppendLine($"            if ({cond}) {{ kind = {(int)p.Kind}u; return {i}u; }}");
                }
                sb.AppendLine("            return 6u; }");
            }
            sb.AppendLine("        default: return 6u;");
            sb.AppendLine("    }");
        }
        else sb.AppendLine("    return 6u;");
        sb.AppendLine("}");
        sb.AppendLine();

        // Dispatch switches for each kind.
        EmitDispatch(sb, "_richApplyLetter", "inout Letter l", "l", active.Where(d => d.Kind == EffectKind.Letter).ToList(), CallTarget);
        EmitDispatch(sb, "_richApplyInk", "inout Ink ink", "ink", active.Where(d => d.Kind == EffectKind.Ink).ToList(), CallTarget);
        EmitDispatch(sb, "_richApplyUnder", "inout Under u", "u", active.Where(d => d.Kind == EffectKind.Under).ToList(), CallTarget);

        string generated = sb.ToString();
        var result = files.Select(f => f.Label == dispatch.File.Label ? (f.Label, generated) : f).ToList();
        return (result, []);
    }

    private static void EmitDispatch(StringBuilder sb, string fnName, string targetDecl, string targetVar,
        List<EffectDef> list, Func<EffectDef, string> callTarget)
    {
        sb.AppendLine($"public void {fnName}(uint id, {targetDecl}, float amount, uint args[6])");
        sb.AppendLine("{");
        if (list.Count > 0)
        {
            sb.AppendLine("    switch (id) {");
            foreach (EffectDef def in list)
            {
                var argExprs = new List<string> { targetVar, "amount" };
                for (int i = 0; i < def.Params.Count; i++)
                {
                    argExprs.Add(def.Params[i].Kind switch
                    {
                        ParamKind.Float => $"asfloat(args[{i}])",
                        ParamKind.Uint => $"args[{i}]",
                        ParamKind.Colour => $"unpackColour(args[{i}])",
                        _ => $"args[{i}]",
                    });
                }
                sb.AppendLine($"        case 0x{NameHash(def.Name):X8}u: {callTarget(def)}({string.Join(", ", argExprs)}); break; // {def.Name}");
            }
            sb.AppendLine("        default: break;");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static string EncodeDefault(EffectParam p) => p.Kind switch
    {
        ParamKind.Float => $"asuint(float({p.DefaultExpr}))",
        ParamKind.Uint => $"uint({p.DefaultExpr})",
        ParamKind.Colour => $"packColour({p.DefaultExpr})",
        _ => "0u",
    };

    private static bool TryParseEffect(FrameModule module, FunctionItem fn, out EffectDef? def, out string? error)
    {
        def = null;
        error = null;
        IReadOnlyList<Token> tokens = module.File.Tokens;
        // Find '(' and matching ')' of the function signature.
        int open = -1;
        for (int k = 0; k < fn.BodyTokens.Start.Value; k++)
            if (tokens[k].Start >= fn.At.Start && tokens[k].Is("(")) { open = k; break; }
        if (open < 0) return true;
        int close = open + 1, depth = 1;
        while (close < tokens.Count && depth > 0)
        {
            if (tokens[close].Is("(")) depth++;
            else if (tokens[close].Is(")")) depth--;
            close++;
        }
        if (depth != 0) return true;

        var rawParams = SplitTopLevel(tokens, open + 1, close - 1);
        if (rawParams.Count < 2) return true;

        // First param must be `inout [alias.]Letter|Ink|Under <name>`.
        (int p0Start, int p0End) = rawParams[0];
        if (p0End - p0Start < 3 || !tokens[p0Start].Is("inout")) return true;
        int typeEnd = p0End - 1; // last token is param name
        string typeText = string.Concat(tokens.Skip(p0Start + 1).Take(typeEnd - (p0Start + 1)).Select(t => t.Text));
        string bareType = typeText.Contains('.') ? typeText[(typeText.LastIndexOf('.') + 1)..] : typeText;
        EffectKind? kind = bareType switch
        {
            "Letter" => EffectKind.Letter,
            "Ink" => EffectKind.Ink,
            "Under" => EffectKind.Under,
            _ => null,
        };
        if (kind is null) return true;

        // Second param must be `float <name>`.
        (int p1Start, int p1End) = rawParams[1];
        if (p1End - p1Start < 2 || !tokens[p1Start].Is("float")) return true;

        // Remaining params: 0..6, each `float|uint|float4 <name> [= default]`.
        var extra = new List<EffectParam>();
        for (int i = 2; i < rawParams.Count; i++)
        {
            if (extra.Count >= MaxParams)
            {
                error = $"effect '{fn.Name}' has more than {MaxParams} parameters after amount";
                return false;
            }
            (int ps, int pe) = rawParams[i];
            if (pe - ps < 2)
            {
                error = $"effect '{fn.Name}': malformed parameter";
                return false;
            }
            string pt = tokens[ps].Text;
            ParamKind? pk = pt switch
            {
                "float" => ParamKind.Float,
                "uint" => ParamKind.Uint,
                "float4" => ParamKind.Colour,
                _ => null,
            };
            if (pk is null)
            {
                error = $"effect '{fn.Name}': parameter type '{pt}' must be float, uint, or float4";
                return false;
            }
            string pName = tokens[ps + 1].Text;
            string defaultExpr = pk switch
            {
                ParamKind.Float => "0.0",
                ParamKind.Uint => "0u",
                ParamKind.Colour => "float4(1, 1, 1, 1)",
                _ => "0",
            };
            if (ps + 2 < pe && tokens[ps + 2].Is("="))
            {
                int ds = tokens[ps + 3].Start;
                int de = tokens[pe - 1].End;
                defaultExpr = module.File.Text[ds..de].Trim();
            }
            extra.Add(new EffectParam(pName, pk.Value, defaultExpr));
        }

        def = new EffectDef(fn.Name, kind.Value, module, fn.Name, extra, fn.Line);
        return true;
    }

    private static List<(int Start, int End)> SplitTopLevel(IReadOnlyList<Token> tokens, int from, int to)
    {
        var parts = new List<(int, int)>();
        int start = from, depth = 0;
        for (int k = from; k < to; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("<")) depth++;
            else if (tokens[k].Is(")") || tokens[k].Is(">")) depth--;
            else if (depth == 0 && tokens[k].Is(","))
            {
                if (k > start) parts.Add((start, k));
                start = k + 1;
            }
        }
        if (to > start) parts.Add((start, to));
        return parts;
    }

    private static HashSet<string> CollectNamedTags(IReadOnlyList<(string Label, string Text)> files)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach ((_, string text) in files)
        {
            foreach (Match lit in StringLiteral().Matches(text))
            {
                string s = lit.Groups[1].Value;
                foreach (Match tag in TagOpen().Matches(s))
                    names.Add(tag.Groups[1].Value.ToLowerInvariant());
                foreach (Match rev in RevealTag().Matches(s))
                    names.Add(rev.Groups[1].Value.ToLowerInvariant());
            }
        }
        return names;
    }

    [GeneratedRegex("\"((?:\\\\.|[^\"\\\\])*)\"")]
    private static partial Regex StringLiteral();

    [GeneratedRegex(@"\[([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex TagOpen();

    [GeneratedRegex(@"\[reveal=([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex RevealTag();
}
