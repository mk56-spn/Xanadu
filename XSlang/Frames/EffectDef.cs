namespace XSlang.Frames;

/// <summary>What of a letter an effect changes, by its first parameter: the bits <c>_richEffectKinds</c> gives.</summary>
internal enum EffectKind { Letter = 1, Ink = 2, Under = 4 }

internal enum ParamKind { Float = 0, Uint = 1, Colour = 2 }

internal sealed record EffectParam(string Name, ParamKind Kind, string DefaultExpr);

/// <summary>A rich-text effect: a public function that starts <c>inout Letter|Ink|Under x, float amount</c>, read from its tokens.</summary>
internal sealed record EffectDef(string Name, EffectKind Kind, FrameModule Module, string FuncName, IReadOnlyList<EffectParam> Params, int Line)
{
    private const int MaxParams = 6;

    /// <summary>Whether it draws past its letter's box: it sets <c>grow</c>, so it is asked for that when quads are sized.</summary>
    public bool Grows { get; private init; }

    public static bool TryParse(FrameModule module, FunctionItem fn, out EffectDef? def, out string? error)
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

        def = new EffectDef(fn.Name, kind.Value, module, fn.Name, extra, fn.Line)
        {
            Grows = tokens.Take(fn.BodyTokens.End.Value).Skip(fn.BodyTokens.Start.Value).Any(t => t.Is("grow")),
        };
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
}
