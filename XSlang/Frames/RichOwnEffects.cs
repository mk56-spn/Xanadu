using System.Text;

namespace XSlang.Frames;

/// <summary>
/// The rich-text effects a game writes itself (<c>engine/rich/own.xs</c>). The engine's programs hold none of their code:
/// a module of the game's is written here, whose first step describes them to the engine, whose last poses the letters that
/// wear one, and which has a look for texts one colours. Only that module is compiled for a game that adds an effect.
/// </summary>
internal static class RichOwnEffects
{
    private const string Alias = "_ownEffects", Describe = "DescribeOwnEffects", Pose = "PoseOwnLetters";

    /// <summary><paramref name="files"/> with the module for <paramref name="own"/>, and its steps first and last in the game's <c>Frame</c>.</summary>
    public static List<(string Label, string Text)> Added(FrameProgram program, List<(string Label, string Text)> files, IReadOnlyList<EffectDef> own)
    {
        if (own.Count == 0 || program.Modules.FirstOrDefault(m => !EngineModules.Has(m.Name) && FrameOf(m) is not null) is not { } game)
            return files;
        FunctionItem frame = FrameOf(game)!;
        string name = game.Name.Replace('.', '_') + "_effects", label = game.File.Label, text = files.First(f => f.Label == label).Text;
        (int open, int close) = (frame.Body.Start, frame.Body.End);
        int header = text.IndexOf(';', game.File.Items.OfType<ModuleItem>().First().At.Start) + 1;
        // On the lines there are: every other line of the game's stays where its author has it.
        string with = $"{text[..header]} using {name} as {Alias};{text[header..open]} {Alias}.{Describe}();{text[open..close]} {Alias}.{Pose}(); {text[close..]}";
        return
        [
            .. files.Select(f => f.Label == label ? (label, with) : f),
            ($"{label[..(label.LastIndexOf('/') + 1)]}{name}.xs", Module(name, own)),
        ];
    }

    private static FunctionItem? FrameOf(FrameModule module) => module.File.Items.OfType<FunctionItem>().FirstOrDefault(f => f.Name == "Frame" && f.List is not null);

    private static string Module(string name, IReadOnlyList<EffectDef> own)
    {
        List<string> modules = [.. own.Select(d => d.Module.Name).Distinct()];
        var sb = new StringBuilder($$"""
            module {{name}};
            using engine.rich.glyphs;
            using engine.rich.own;
            using engine.rich.pose;
            using engine.rich.shade;
            using engine.rich.letters;
            using engine.rich.dispatch;
            using engine.rich.effects;
            using engine.rich.rich;
            {{string.Join('\n', modules.Select((m, i) => $"using {m} as _rfx{i};"))}}

            """);
        void Dispatch(string function, string engines, string target, EffectKind kind, bool sizing = false)
        {
            sb.AppendLine($"void {function}(uint id, inout {kind} {target}, float amount, uint args[6])");
            sb.AppendLine("{");
            sb.AppendLine("    switch (id) {");
            foreach (EffectDef def in own.Where(d => d.Kind == kind && (d.Grows || !sizing)))
                sb.AppendLine($"        {RichEffects.Case(def, $"_rfx{modules.IndexOf(def.Module.Name)}.{def.FuncName}", target)}");
            sb.AppendLine($"        default: {engines}(id, {target}, amount, args); break;");
            sb.AppendLine("    }");
            sb.AppendLine("}");
        }
        Dispatch("letterBy", "_richApplyLetter", "l", EffectKind.Letter);
        Dispatch("sizeInkBy", "_richSizeInk", "ink", EffectKind.Ink, sizing: true);
        Dispatch("sizeUnderBy", "_richSizeUnder", "u", EffectKind.Under, sizing: true);
        sb.Append(Described(own));
        sb.AppendLine($$"""
            public void {{Pose}}(Entity e, in RichState s, in DrawRect r)
            {
                if ((s.flags & RichWearsOwn) == 0u) return;
                richOwnLetters.ensure(s.first + s.glyphs);
                if (s.first + s.glyphs > richOwnLetters.rows) return;
                uint noArgs[6] = { 0u, 0u, 0u, 0u, 0u, 0u };
                for (uint i = 0u; i < s.glyphs; i++) {
                    RichGlyph g = onTarget(s.first + i, r.rect.xy);
                    RichSpan sp = richSpans[s.spanFirst + glyphSpan(g)];
                    float reveal = s.clock - g.revealAt;
                    Letter l = letterAt(g, sp, i, s.glyphs, reveal, r.rect);
                    Under under = underSizing(g, sp);
                    Ink ink = inkSizing(g);
                    for (uint k = 0u; k < spanEffectCount(sp); k++) {
                        RichEffect fx = richEffects[s.effectFirst + spanEffectOffset(sp) + k];
                        float amount = effectAmount(fx, at<Letters>(e), i);
                        if (amount != 0.0) letterBy(fx.id, l, amount, fx.args);
                        sizeUnderBy(fx.id, under, 1.0, fx.args);
                        sizeInkBy(fx.id, ink, 1.0, fx.args);
                    }
                    float left;
                    uint reveals = revealEffect(sp, reveal, left);
                    if (left > 0.0) letterBy(reveals, l, left, noArgs);
                    RichOwnLetter* to = richOwnLetters + s.first + i;
                    to->pose = letterPose(g, sp, l);
                    to->under.grow = under.grow;
                    to->under.cell = under.cell;
                    to->ink.grow = ink.grow;
                    to->ink.cell = false;
                }
            }
            """);
        if (!own.Any(d => d.Kind != EffectKind.Letter))
            return sb.ToString();
        Dispatch("inkBy", "_richApplyInk", "ink", EffectKind.Ink);
        Dispatch("underBy", "_richApplyUnder", "u", EffectKind.Under);
        sb.AppendLine("""
            colour OwnRichLook(Entity e, in RichState s, in DrawRect r, DynamicMesh mesh, RichOwnComplex, Pixel px)
            {
                if (isCut(e, r, px.screenUv)) discard;
                RichPixel p = richPixel(mesh.at<RichQuad>(px.primId), s, r, px.local);
                unbend(p, e, s, r);
                RichShade shade = shadeStart(p.g, p.sp, p.idx, p.layer, p.local, p.bent, p.v);
                for (uint k = 0u; k < spanEffectCount(p.sp) && p.layer != 0; k++) {
                    RichEffect fx = richEffects[s.effectFirst + spanEffectOffset(p.sp) + k];
                    float amount = effectAmount(fx, at<Letters>(e), p.idx);
                    if (amount == 0.0) continue;
                    if (p.layer == 1) underBy(fx.id, shade.under, amount, fx.args);
                    else inkBy(fx.id, shade.ink, amount, fx.args);
                }
                if (p.layer == 2 && p.sp.reveal != 0u) {
                    uint noArgs[6] = { 0u, 0u, 0u, 0u, 0u, 0u };
                    inkBy(p.sp.reveal, shade.ink, 1.0 - saturate(shade.reveal / RichRevealTime), noArgs);
                }
                return shadeEnd(shade);
            }
            """);
        return sb.ToString();
    }

    /// <summary>The step that says what they are called and take: every frame that it still does, and what only when it changed.</summary>
    private static string Described(IReadOnlyList<EffectDef> own)
    {
        var rows = new StringBuilder();
        int row = 0;
        foreach (IGrouping<string, EffectDef> named in own.GroupBy(d => d.Name.ToLowerInvariant(), StringComparer.Ordinal))
        {
            string at = $"richOwnEffects[{row++}]";
            rows.AppendLine($"    {at}.id = 0x{RichEffects.NameHash(named.Key):X8}u; {at}.kinds = {RichEffects.Kinds(named)}u; // {named.Key}");
            IReadOnlyList<EffectParam> takes = named.First().Params;
            for (int i = 0; i < 6; i++)
                rows.AppendLine(i < takes.Count
                    ? $"    {at}.names[{i}] = 0x{RichEffects.NameHash(takes[i].Name):X8}u; {at}.types[{i}] = {(int)takes[i].Kind}u; {at}.defaults[{i}] = {RichEffects.EncodeDefault(takes[i])};"
                    : $"    {at}.names[{i}] = 0u; {at}.types[{i}] = 0u; {at}.defaults[{i}] = 0u;");
        }
        string says = rows.ToString();
        string version = $"0x{says.Aggregate(0x811C9DC5u, (h, c) => unchecked((h ^ c) * 16777619u)) | 1u:X8}u";
        return $$"""
            public void {{Describe}}()
            {
                RichOwn.told = time;
                if (RichOwn.version == {{version}}) return;
                RichOwn.version = {{version}};
                RichOwn.count = {{row}}u;
            {{says}}}

            """;
    }
}
