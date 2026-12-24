using System.Text;
using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// Discovers rich-text effect functions (<c>public void name(inout Letter|Ink|Under x, float amount [, params...])</c>)
/// across all modules. The engine's go into <c>engine/rich/dispatch.xs</c>, the same in every game; a game's own into steps
/// and a look of the game's (<see cref="RichOwnEffects"/>).
/// </summary>
public static partial class RichEffects
{
    private const string DispatchModule = "engine.rich.dispatch";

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
    /// Scans <paramref name="program"/> for rich-text effects and returns the files with the dispatch written and the
    /// game's own effects added, or null if the program doesn't use <c>engine.rich.dispatch</c>.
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
                if (EffectDef.TryParse(module, fn, out EffectDef? def, out string? error))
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

        foreach ((string label, string text) in files)
            foreach (Match driven in DrivenEffect().Matches(text))
            {
                string name = driven.Groups[1].Value;
                if (!defs.Exists(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    problems.Add(new XsError(label, text.AsSpan(0, driven.Index).Count('\n') + 1, $"no letter effect is called {name}: one is a public function that starts 'inout Letter l, float amount'"));
            }

        if (problems.Count > 0)
            return (null, problems);

        // Only the engine's own, all of them: rich text is then the same program in every game.
        List<EffectDef> active = [.. defs.Where(d => EngineModules.Has(d.Module.Name))];
        var byName = active.GroupBy(d => d.Name.ToLowerInvariant(), StringComparer.Ordinal).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"module {DispatchModule};");
        sb.AppendLine("using engine.rich.glyphs;");
        sb.AppendLine("using engine.rich.own;");
        foreach (string module in active.Select(d => d.Module.Name).Distinct())
            sb.AppendLine($"using {module};");
        sb.AppendLine();

        // _richEffectKinds
        sb.AppendLine("public uint _richEffectKinds(uint id)");
        sb.AppendLine("{");
        sb.AppendLine("    switch (id) {");
        foreach (var g in byName)
            sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: return {Kinds(g)}u; // {g.Key}");
        sb.AppendLine("        default: return ownKinds(id);");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectDefaults
        sb.AppendLine("public void _richEffectDefaults(uint id, out uint args[6])");
        sb.AppendLine("{");
        sb.AppendLine("    args[0] = 0u; args[1] = 0u; args[2] = 0u; args[3] = 0u; args[4] = 0u; args[5] = 0u;");
        sb.AppendLine("    switch (id) {");
        foreach (var g in byName)
            sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: {string.Concat(g.First().Params.Select((p, i) => $"args[{i}] = {EncodeDefault(p)}; "))}break; // {g.Key}");
        sb.AppendLine("        default: ownDefaults(id, args); break;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectParam: keyHash == 0 means positional slot 0. Returns slot (0..5) or 6 if unknown; kind 0=float,1=uint,2=colour.
        sb.AppendLine("public uint _richEffectParam(uint id, uint keyHash, out uint kind)");
        sb.AppendLine("{");
        sb.AppendLine("    kind = 0u;");
        sb.AppendLine("    switch (id) {");
        foreach (var g in byName)
            sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: {string.Concat(g.First().Params.Select((p, i) => $"if ({(i == 0 ? "keyHash == 0u || " : "")}keyHash == 0x{NameHash(p.Name):X8}u) {{ kind = {(int)p.Kind}u; return {i}u; }} "))}return 6u; // {g.Key}");
        sb.AppendLine("        default: return ownParam(id, keyHash, kind);");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        // _richEffectSlotKind: a parameter's kind by its place.
        sb.AppendLine("public uint _richEffectSlotKind(uint id, uint slot)");
        sb.AppendLine("{");
        sb.AppendLine("    switch (id) {");
        foreach (var g in byName)
            sb.AppendLine($"        case 0x{NameHash(g.Key):X8}u: {string.Concat(g.First().Params.Select((p, i) => p.Kind == ParamKind.Float ? "" : $"if (slot == {i}u) return {(int)p.Kind}u; "))}return 0u; // {g.Key}");
        sb.AppendLine("        default: return ownSlotKind(id, slot);");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        void Dispatch(string function, string target, EffectKind kind, bool sizing = false)
        {
            sb.AppendLine($"public void {function}(uint id, inout {kind} {target}, float amount, uint args[6])");
            sb.AppendLine("{");
            sb.AppendLine("    switch (id) {");
            foreach (EffectDef def in active.Where(d => d.Kind == kind && (d.Grows || !sizing)))
                sb.AppendLine($"        {Case(def, def.FuncName, target)}");
            sb.AppendLine("        default: break;");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
        }
        Dispatch("_richApplyLetter", "l", EffectKind.Letter);
        Dispatch("_richApplyInk", "ink", EffectKind.Ink);
        Dispatch("_richApplyUnder", "u", EffectKind.Under);
        Dispatch("_richSizeInk", "ink", EffectKind.Ink, sizing: true);
        Dispatch("_richSizeUnder", "u", EffectKind.Under, sizing: true);

        string generated = sb.ToString();
        List<(string Label, string Text)> result = [.. files.Select(f => f.Label == dispatch.File.Label ? (f.Label, generated) : f)];
        return (RichOwnEffects.Added(program, result, [.. defs.Except(active)]), []);
    }

    /// <summary>The kinds of the effects of one name, as <c>_richEffectKinds</c> gives them.</summary>
    internal static int Kinds(IEnumerable<EffectDef> named) => named.Aggregate(0, (all, d) => all | (int)d.Kind);

    /// <summary>A switch's case that applies <paramref name="def"/>, called as <paramref name="function"/>, to <paramref name="target"/>.</summary>
    internal static string Case(EffectDef def, string function, string target)
    {
        IEnumerable<string> args = def.Params.Select((p, i) => p.Kind switch
        {
            ParamKind.Float => $"asfloat(args[{i}])",
            ParamKind.Colour => $"unpackColour(args[{i}])",
            _ => $"args[{i}]",
        });
        return $"case 0x{NameHash(def.Name):X8}u: {function}({string.Join(", ", args.Prepend("amount").Prepend(target))}); break; // {def.Name}";
    }

    internal static string EncodeDefault(EffectParam p) => p.Kind switch
    {
        ParamKind.Float => $"asuint(float({p.DefaultExpr}))",
        ParamKind.Uint => $"uint({p.DefaultExpr})",
        ParamKind.Colour => $"packColour({p.DefaultExpr})",
        _ => "0u",
    };

    /// <summary>What a reaction's letters lower to (<see cref="ReactionWriter"/>).</summary>
    [GeneratedRegex(@"\.letterEffect\([^;]*?/\*(\w+)\*/")]
    private static partial Regex DrivenEffect();
}
