namespace XSlang.Frames;

/// <summary>
/// Resolves which <c>alias.Name</c> occurrences in each module's token stream refer to the module alias rather than a
/// variable, parameter, or field that shares the alias's name (§5.1). Populates <see cref="FrameModule.AliasTokens"/>.
/// </summary>
internal static class AliasResolver
{
    private static readonly HashSet<string> Qualifiers = ["in", "out", "inout", "ref", "const", "static", "groupshared", "precise"];
    private static readonly HashSet<string> NotTypeHeads =
    [
        "return", "else", "do", "case", "if", "for", "while", "switch", "break", "continue", "discard", "new", "delete", "as", "is",
    ];
    private static readonly HashSet<string> CommandVerbs = ["Spawn", "SpawnChild", "Add", "Remove", "Emit", "EmitAfter", "Set"];

    public static void Resolve(FrameProgram program)
    {
        foreach (FrameModule module in program.Modules)
        {
            module.AliasTokens.Clear();
            if (module.Aliases.Count == 0)
                continue;
            IReadOnlyList<Token> tokens = module.File.Tokens;
            int k = 0;
            foreach (Item item in module.File.Items.OrderBy(i => i.At.Start))
            {
                while (k < tokens.Count && tokens[k].Start < item.At.Start)
                    k++;
                int from = k;
                while (k < tokens.Count && tokens[k].End <= item.At.End)
                    k++;
                if (item is ModuleItem or ImportItem)
                    continue;
                if (item is FunctionItem fn)
                    ScanFunction(program, module, tokens, from, fn.BodyTokens.Start.Value, fn.BodyTokens.End.Value);
                else if (item is ComponentItem or EventItem or RelationItem || item is SlangItem slang && FrameTypes.SlangKind(slang, module.File.Text) == TypeKind.Struct)
                    ScanTypeBody(program, module, tokens, from, k);
                else
                    MarkAll(module, tokens, from, k);
            }
        }
    }

    private static void MarkAll(FrameModule module, IReadOnlyList<Token> tokens, int from, int to)
    {
        for (int k = from; k < to; k++)
            if (LexicalAlias(module, tokens, k))
                module.AliasTokens.Add(k);
    }

    private static bool LexicalAlias(FrameModule module, IReadOnlyList<Token> tokens, int k) =>
        module.Aliases.ContainsKey(tokens[k].Text) && k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].IsWord
        && (k == 0 || !tokens[k - 1].Is(".") && !tokens[k - 1].Is("->"));

    private static void ScanFunction(FrameProgram program, FrameModule module, IReadOnlyList<Token> tokens, int sigFrom, int bodyFrom, int bodyTo)
    {
        // Return type and parameter types are always type positions; collect parameter names and types too.
        var paramsScope = new Dictionary<string, string>(StringComparer.Ordinal);
        int open = -1, close = -1;
        for (int k = sigFrom; k < bodyFrom; k++)
        {
            if (LexicalAlias(module, tokens, k))
            {
                module.AliasTokens.Add(k);
                k += 2;
                continue;
            }
            if (open < 0 && tokens[k].Is("("))
            {
                open = k;
                close = Match(tokens, k, bodyFrom);
            }
        }
        if (open >= 0 && close > open)
            ReadParams(module, tokens, open + 1, close, paramsScope);
        ScanBlock(program, module, tokens, bodyFrom, bodyTo, [paramsScope]);
    }

    private static void ReadParams(FrameModule module, IReadOnlyList<Token> tokens, int from, int to, Dictionary<string, string> scope)
    {
        int start = from, depth = 0;
        for (int k = from; k <= to; k++)
        {
            if (k < to)
                depth += tokens[k].Is("(") || tokens[k].Is("<") || tokens[k].Is("[") ? 1 : tokens[k].Is(")") || tokens[k].Is(">") || tokens[k].Is("]") ? -1 : 0;
            if (k < to && (depth > 0 || !tokens[k].Is(",")))
                continue;
            ReadSingleParam(module, tokens, start, k, scope);
            start = k + 1;
        }
    }

    private static void ReadSingleParam(FrameModule module, IReadOnlyList<Token> tokens, int from, int to, Dictionary<string, string> scope)
    {
        int k = from;
        if (k < to && tokens[k].Is("!"))
            k++;
        while (k < to && tokens[k].IsWord && Qualifiers.Contains(tokens[k].Text))
            k++;
        if (k >= to || !tokens[k].IsWord)
            return;
        string type = ReadType(module, tokens, ref k, to, markAliases: false);
        bool array = false;
        while (k < to && tokens[k].Is("*"))
            k++;
        if (k + 1 < to && tokens[k].Is("[") && tokens[k + 1].Is("]"))
        {
            array = true;
            k += 2;
        }
        if (k < to && tokens[k].IsWord)
            scope[tokens[k].Text] = array ? type + "[]" : type;
    }

    private static void ScanTypeBody(FrameProgram program, FrameModule module, IReadOnlyList<Token> tokens, int from, int to)
    {
        int open = -1;
        for (int k = from; k < to; k++)
            if (tokens[k].Is("{")) { open = k; break; }
        if (open < 0)
        {
            MarkAll(module, tokens, from, to);
            return;
        }
        MarkAll(module, tokens, from, open);
        int close = Match(tokens, open, to);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        int stmt = open + 1, depth = 0;
        for (int k = open + 1; k < close; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
            {
                if (depth == 0 && tokens[k].Is("{") && k > stmt && tokens[k - 1].Is(")"))
                {
                    int bodyEnd = Match(tokens, k, close);
                    var methodScope = new Dictionary<string, string>(fields, StringComparer.Ordinal);
                    int pOpen = -1;
                    for (int m = stmt; m < k; m++)
                    {
                        if (LexicalAlias(module, tokens, m)) { module.AliasTokens.Add(m); m += 2; continue; }
                        if (pOpen < 0 && tokens[m].Is("(")) { pOpen = m; ReadParams(module, tokens, m + 1, Match(tokens, m, k), methodScope); break; }
                    }
                    ScanBlock(program, module, tokens, k + 1, bodyEnd, [methodScope]);
                    k = bodyEnd;
                    stmt = k + 1;
                    continue;
                }
                depth++;
            }
            else if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}"))
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth == 0 && tokens[k].Is(";"))
            {
                TryReadDecl(module, tokens, stmt, k, fields, markAliases: true);
                stmt = k + 1;
            }
        }
    }

    private static void ScanBlock(FrameProgram program, FrameModule module, IReadOnlyList<Token> tokens, int from, int to, List<Dictionary<string, string>> scopes)
    {
        var cmdParens = new HashSet<int>();
        var forScopes = new Stack<(int Depth, int HeaderEnd, bool Pending, bool Braced)>();
        bool atStatement = true;
        for (int k = from; k < to; k++)
        {
            Token tok = tokens[k];
            if (tok.Is("for") && k + 1 < to && tokens[k + 1].Is("("))
            {
                int headerEnd = Match(tokens, k + 1, to);
                scopes.Add(new Dictionary<string, string>(StringComparer.Ordinal));
                forScopes.Push((scopes.Count, headerEnd, true, false));
                int semi = k + 2;
                while (semi < headerEnd && !tokens[semi].Is(";"))
                    semi++;
                TryReadDecl(module, tokens, k + 2, semi, scopes[^1], markAliases: true);
                atStatement = false;
                k = k + 1;
                continue;
            }
            if (tok.Is("{"))
            {
                if (forScopes.Count > 0 && forScopes.Peek().Pending && k > forScopes.Peek().HeaderEnd)
                {
                    (int d, int h, _, _) = forScopes.Pop();
                    forScopes.Push((d, h, false, true));
                }
                else
                {
                    scopes.Add(new Dictionary<string, string>(StringComparer.Ordinal));
                }
                atStatement = true;
                continue;
            }
            if (tok.Is("}"))
            {
                if (scopes.Count > 1)
                    scopes.RemoveAt(scopes.Count - 1);
                if (forScopes.Count > 0 && forScopes.Peek().Braced && forScopes.Peek().Depth == scopes.Count + 1)
                    forScopes.Pop();
                atStatement = true;
                continue;
            }
            if (tok.Is(";"))
            {
                while (forScopes.Count > 0 && !forScopes.Peek().Braced && k > forScopes.Peek().HeaderEnd && forScopes.Peek().Depth == scopes.Count)
                {
                    forScopes.Pop();
                    if (scopes.Count > 1)
                        scopes.RemoveAt(scopes.Count - 1);
                }
                atStatement = true;
                continue;
            }
            if (tok.Is("cmd") && k + 3 < to && tokens[k + 1].Is(".") && CommandVerbs.Contains(tokens[k + 2].Text) && tokens[k + 3].Is("("))
                cmdParens.Add(k + 3);

            if (atStatement && tok.IsWord && !NotTypeHeads.Contains(tok.Text))
            {
                int stmtEnd = FindStmtEnd(tokens, k, to);
                if (TryReadDecl(module, tokens, k, stmtEnd, scopes[^1], markAliases: true) is { } afterType)
                {
                    atStatement = false;
                    k = afterType - 1;
                    continue;
                }
                atStatement = false;
            }
            else if (!tok.Is(")"))
            {
                atStatement = false;
            }

            if (!LexicalAlias(module, tokens, k))
                continue;
            string alias = tok.Text, used = module.Aliases[alias], member = tokens[k + 2].Text;
            if (Lookup(scopes, alias) is not { } varType)
            {
                module.AliasTokens.Add(k);
                k += 2;
                continue;
            }
            if (InTypeArgs(tokens, k, from, to) || IsTypeAfter(tokens, k + 3, to) || IsCommandArg(tokens, k, from, cmdParens) && program.Declares(used, member))
            {
                module.AliasTokens.Add(k);
                k += 2;
                continue;
            }
            if (AliasMembers.HasMember(program, module, varType, member))
                continue;
            if (program.Exports(used, member) || (program.Hides(used, member) && AliasMembers.IsKnownType(program, module, varType)))
            {
                module.AliasTokens.Add(k);
                k += 2;
            }
        }
    }

    private static bool InTypeArgs(IReadOnlyList<Token> tokens, int k, int from, int to)
    {
        int i = k - 1;
        while (i >= from && (tokens[i].IsWord || tokens[i].Is(".") || tokens[i].Is(",") || tokens[i].Is("*")))
            i--;
        if (i <= from || !tokens[i].Is("<") || !tokens[i - 1].IsWord)
            return false;
        int j = k + 3;
        while (j < to && (tokens[j].IsWord || tokens[j].Is(".") || tokens[j].Is(",") || tokens[j].Is("*")))
            j++;
        return j < to && tokens[j].Is(">");
    }

    /// <summary>If tokens <paramref name="from"/>..<paramref name="to"/> start a variable declaration, adds every declarator to <paramref name="scope"/> and returns the token after the type.</summary>
    private static int? TryReadDecl(FrameModule module, IReadOnlyList<Token> tokens, int from, int to, Dictionary<string, string> scope, bool markAliases)
    {
        int k = from;
        while (k < to && tokens[k].IsWord && Qualifiers.Contains(tokens[k].Text))
            k++;
        if (k >= to || !tokens[k].IsWord || NotTypeHeads.Contains(tokens[k].Text))
            return null;
        int typeToken = k;
        string type = ReadType(module, tokens, ref k, to, markAliases: false);
        while (k < to && tokens[k].Is("*"))
            k++;
        if (k >= to || !tokens[k].IsWord)
            return null;
        // Guard against `a = b`, `return x`, or `Foo(...)` misread as declarations.
        if (type == "return" || k + 1 < to && tokens[k + 1].Is("("))
            return null;
        if (markAliases && LexicalAlias(module, tokens, typeToken))
            module.AliasTokens.Add(typeToken);
        int afterType = k;
        while (k < to && tokens[k].IsWord)
        {
            string name = tokens[k++].Text;
            scope[name] = type;
            int depth = 0;
            while (k < to && (depth > 0 || !tokens[k].Is(",") && !tokens[k].Is(";")))
            {
                if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{")) depth++;
                else if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}")) depth = Math.Max(0, depth - 1);
                k++;
            }
            if (k >= to || !tokens[k].Is(","))
                break;
            k++;
        }
        return afterType;
    }

    private static string ReadType(FrameModule module, IReadOnlyList<Token> tokens, ref int k, int to, bool markAliases)
    {
        int start = k++;
        if (k + 1 < to && tokens[k].Is(".") && tokens[k + 1].IsWord)
        {
            if (markAliases && module.Aliases.ContainsKey(tokens[start].Text))
                module.AliasTokens.Add(start);
            k += 2;
        }
        if (k < to && tokens[k].Is("<"))
        {
            int depth = 0;
            do
            {
                depth += tokens[k].Is("<") ? 1 : tokens[k].Is(">") ? -1 : 0;
                k++;
            } while (depth > 0 && k < to);
        }
        return string.Concat(tokens.Skip(start).Take(k - start).Select(t => t.Text));
    }

    private static bool IsTypeAfter(IReadOnlyList<Token> tokens, int k, int to) =>
        k < to && (tokens[k].IsWord || tokens[k].Is("*") || (k + 1 < to && tokens[k].Is("[") && tokens[k + 1].Is("]")));

    private static bool IsCommandArg(IReadOnlyList<Token> tokens, int k, int from, HashSet<int> cmdParens)
    {
        if (k <= from || !(tokens[k - 1].Is("(") || tokens[k - 1].Is(",")))
            return false;
        int depth = 0;
        for (int i = k - 1; i >= from; i--)
        {
            if (tokens[i].Is(")") || tokens[i].Is("]") || tokens[i].Is("}")) depth++;
            else if (tokens[i].Is("(") || tokens[i].Is("[") || tokens[i].Is("{"))
            {
                if (depth == 0)
                    return cmdParens.Contains(i);
                depth--;
            }
        }
        return false;
    }

    private static string? Lookup(List<Dictionary<string, string>> scopes, string name)
    {
        for (int i = scopes.Count - 1; i >= 0; i--)
            if (scopes[i].TryGetValue(name, out string? type))
                return type;
        return null;
    }

    private static int FindStmtEnd(IReadOnlyList<Token> tokens, int from, int to)
    {
        int depth = 0;
        for (int k = from; k < to; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{")) depth++;
            else if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}")) depth = Math.Max(0, depth - 1);
            else if (depth == 0 && tokens[k].Is(";")) return k;
        }
        return to;
    }

    private static int Match(IReadOnlyList<Token> tokens, int open, int to)
    {
        int depth = 0;
        for (int k = open; k < to; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{")) depth++;
            else if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}"))
                if (--depth == 0)
                    return k;
        }
        return to;
    }
}
