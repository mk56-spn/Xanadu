using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// ResolvePackages: links every name to the declaration it means under the package rules: own file's declarations,
/// then those of modules it <c>use</c>s (same package: all; other packages: public only), and marks
/// <c>alias.Name</c> / <c>module.path.Name</c> references with their span. Reports ambiguous public names, internals
/// used across packages, and qualified names the module doesn't declare.
/// </summary>
internal sealed class ResolvePackages(PackageState state) : QuerySystem<Lexeme>
{
    private readonly PackageState _state = state;

    private readonly record struct Symbol(Entity Item, PackageState.DeclInfo Decl);

    private sealed record Import(string Module, string? Alias, string Package, string[] Parts, IReadOnlyDictionary<string, Symbol> Names);

    protected override void OnUpdate()
    {
        EntityStore store = Query.Store;
        Entity[] files = [.. Analysis.Each(store.Query<SourceText, Label>()).OrderBy(file => file.Id)];
        Entity[] items = [.. Analysis.Each(store.Query<Parsed>()).OrderBy(item => item.Id)];
        var byModule = new Dictionary<string, Dictionary<string, Symbol>>(StringComparer.Ordinal);
        var byFile = new Dictionary<int, Dictionary<string, Symbol>>();
        var modulePackages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Entity file in files)
        {
            if (!_state.Files.TryGetValue(file.Id, out PackageState.FileInfo? info))
                continue;
            if (info.Module.Length > 0)
                modulePackages[info.Module] = info.Package;
        }
        foreach (Entity item in items)
        {
            if (!_state.Decls.TryGetValue(item.Id, out PackageState.DeclInfo? decl))
                continue;
            Symbol symbol = new(item, decl);
            string module = symbol.Decl.Module;
            if (module.Length > 0)
            {
                if (!byModule.TryGetValue(module, out var map))
                    byModule[module] = map = new(StringComparer.Ordinal);
                map.TryAdd(symbol.Decl.Name, symbol);
            }
            Entity file = item.Parent;
            if (!byFile.TryGetValue(file.Id, out var own))
                byFile[file.Id] = own = new(StringComparer.Ordinal);
            own.TryAdd(symbol.Decl.Name, symbol);
        }

        var byScope = new Dictionary<(int ScopeId, string Name), List<Entity>>();
        foreach (Entity decl in store.Query<Named>().Entities)
        {
            if (decl.Parent.HasComponent<Reach>())
            {
                var key = (decl.Parent.Id, decl.GetComponent<Named>().Value);
                if (!byScope.TryGetValue(key, out List<Entity>? list))
                    byScope[key] = list = [];
                list.Add(decl);
            }
        }

        foreach (Entity file in files)
        {
            PackageState.FileInfo info = _state.Files[file.Id];
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            bool[] skipped = Skipped(file, tokens);
            var imports = new List<Import>();
            foreach (Entity entity in Analysis.Items(file))
            {
                if (entity.GetComponent<Parsed>().Item is not ImportItem import)
                    continue;
                if (!byModule.TryGetValue(import.Module, out var names))
                    continue;
                string package = modulePackages.GetValueOrDefault(import.Module, "");
                imports.Add(new Import(import.Module, import.Alias, package, import.Module.Split('.'), names));
            }

            var own = byFile.GetValueOrDefault(file.Id) ?? [];
            // Unqualified names: locals and fields first, then the file's own, then unaliased imports.
            for (int k = 0; k < tokens.Length; k++)
            {
                Token token = tokens[k];
                Entity word = words[k];
                if (!token.IsWord || skipped[k] || word.Tags.HasAny(Tags.Get<Word.Member, Word.Keyword>())
                    || word.GetIncomingLinks<Declares>().Count > 0)
                    continue;
                if (Local(word, token, byScope) is { IsNull: false } local)
                {
                    word.AddComponent(new Means(local));
                    continue;
                }
                if (own.TryGetValue(token.Text, out Symbol mine))
                {
                    word.AddComponent(new Means(mine.Item));
                    continue;
                }
                var found = new List<Symbol>();
                var hidden = new List<Symbol>();
                foreach (Import import in imports)
                {
                    if (import.Alias is not null || !import.Names.TryGetValue(token.Text, out Symbol symbol))
                        continue;
                    bool same = info.Package.Length > 0 && symbol.Decl.Package == info.Package;
                    if (same || symbol.Decl.Exported)
                    {
                        if (!found.Exists(s => s.Item.Id == symbol.Item.Id))
                            found.Add(symbol);
                    }
                    else if (!hidden.Exists(s => s.Item.Id == symbol.Item.Id))
                        hidden.Add(symbol);
                }
                if (found.Count == 1)
                    word.AddComponent(new Means(found[0].Item));
                else if (found.Count > 1)
                {
                    string modules = string.Join(", ", found.Select(s => s.Decl.Module));
                    Analysis.Report(word, $"{token.Text} is ambiguous: declared in {modules}; qualify it as {found[0].Decl.Module}.{token.Text} or with a use alias", token.Line);
                }
                else if (hidden.Count > 0)
                {
                    Symbol hiddenSymbol = hidden[0];
                    Analysis.Report(word, $"{token.Text} is internal to package {hiddenSymbol.Decl.Package}; declare it public to use it from {(info.Package.Length > 0 ? info.Package : "another package")}", token.Line);
                }
                else if (token.Text.EndsWith("Length", StringComparison.Ordinal))
                {
                    string baseName = token.Text[..^"Length".Length];
                    var derived = new List<Symbol>();
                    if (own.TryGetValue(baseName, out Symbol baseOwn) && baseOwn.Decl.Kind == "string")
                        derived.Add(baseOwn);
                    foreach (Import import in imports)
                    {
                        if (import.Alias is not null || !import.Names.TryGetValue(baseName, out Symbol baseSymbol) || baseSymbol.Decl.Kind != "string")
                            continue;
                        bool same = info.Package.Length > 0 && baseSymbol.Decl.Package == info.Package;
                        if ((same || baseSymbol.Decl.Exported) && !derived.Exists(s => s.Item.Id == baseSymbol.Item.Id))
                            derived.Add(baseSymbol);
                    }
                    if (derived.Count == 1)
                    {
                        word.AddComponent(new Means(derived[0].Item));
                        _state.Qualified[word.Id] = (token.Start, token.End, "Length");
                    }
                }
            }

            // Qualified names: alias.Name and module.path.Name.
            var aliases = new Dictionary<string, Import>(StringComparer.Ordinal);
            foreach (Import import in imports)
                if (import.Alias is { } alias)
                    aliases.TryAdd(alias, import);
            for (int k = 0; k < tokens.Length; k++)
            {
                Token token = tokens[k];
                if (!token.IsWord || skipped[k] || (k > 0 && tokens[k - 1].Is(".")))
                    continue;
                Entity word = words[k];
                if (word.HasComponent<Means>() && !_state.Decls.ContainsKey(word.GetComponent<Means>().Target.Id))
                    continue;
                Import? match = null;
                int nameAt = -1;
                foreach (Import import in imports)
                {
                    int at = MatchPath(tokens, k, import.Parts);
                    if (at >= 0 && (nameAt < 0 || at > nameAt))
                        (match, nameAt) = (import, at);
                }
                if (aliases.TryGetValue(token.Text, out Import? byAlias)
                    && k + 2 < tokens.Length && tokens[k + 1].Is(".") && tokens[k + 2].IsWord
                    && (nameAt < 0 || k + 2 > nameAt))
                    (match, nameAt) = (byAlias, k + 2);
                if (match is null || nameAt < 0 || nameAt >= tokens.Length)
                    continue;
                Token nameToken = tokens[nameAt];
                Entity nameWord = words[nameAt];
                k = nameAt;
                if (!match.Names.TryGetValue(nameToken.Text, out Symbol target))
                {
                    Analysis.Report(nameWord, $"{match.Module} declares no {nameToken.Text}", nameToken.Line);
                    continue;
                }
                bool samePackage = info.Package.Length > 0 && target.Decl.Package == info.Package;
                if (!samePackage && !target.Decl.Exported)
                {
                    Analysis.Report(nameWord, $"{nameToken.Text} is internal to package {target.Decl.Package}; declare it public to use it from {(info.Package.Length > 0 ? info.Package : "another package")}", nameToken.Line);
                    continue;
                }
                nameWord.AddComponent(new Means(target.Item));
                _state.Qualified[nameWord.Id] = (token.Start, nameToken.End, "");
            }
        }
    }

    /// <summary>Index of the qualified name's word when tokens at <paramref name="k"/> spell module path <paramref name="parts"/> then <c>.Name</c>; -1 when not.</summary>
    private static int MatchPath(Token[] tokens, int k, string[] parts)
    {
        int at = k;
        for (int p = 0; p < parts.Length; p++)
        {
            if (at >= tokens.Length || !tokens[at].IsWord || tokens[at].Text != parts[p])
                return -1;
            at++;
            if (at >= tokens.Length || !tokens[at].Is("."))
                return -1;
            at++;
        }
        return at < tokens.Length && tokens[at].IsWord ? at : -1;
    }

    /// <summary>Whether the token is inside a module/use line or a Slang import line (not author code to rename).</summary>
    private static bool[] Skipped(Entity file, Token[] tokens)
    {
        var spans = new List<Span>();
        foreach (Entity item in Analysis.Items(file))
        {
            Item parsed = item.GetComponent<Parsed>().Item;
            if (parsed is ModuleItem or ImportItem)
                spans.Add(parsed.At);
            else if (parsed is SlangItem slang)
            {
                string text = file.GetComponent<SourceText>().Value;
                int from = Math.Clamp(slang.At.Start, 0, text.Length), to = Math.Clamp(slang.At.End, from, text.Length);
                string head = text[from..to].TrimStart();
                if (head.StartsWith("import ", StringComparison.Ordinal) || head.StartsWith("using ", StringComparison.Ordinal)
                    || head.StartsWith("implementing ", StringComparison.Ordinal) || head.StartsWith("__include ", StringComparison.Ordinal))
                    spans.Add(slang.At);
            }
        }
        bool[] skipped = new bool[tokens.Length];
        for (int k = 0; k < tokens.Length; k++)
        {
            int at = tokens[k].Start;
            foreach (Span span in spans)
                if (at >= span.Start && at < span.End)
                    (skipped[k]) = true;
        }
        return skipped;
    }

    private static Entity Local(Entity word, Token token, Dictionary<(int ScopeId, string Name), List<Entity>> byScope)
    {
        for (Entity scope = word.HasComponent<Inside>() ? word.GetComponent<Inside>().Scope : default;
             !scope.IsNull && scope.HasComponent<Reach>(); scope = scope.Parent)
        {
            if (!byScope.TryGetValue((scope.Id, token.Text), out List<Entity>? scoped))
                continue;
            foreach (Entity candidate in scoped)
                if (!candidate.Tags.Has<Kind.Local>() || scope.Tags.Has<Scope.Struct>()
                    || candidate.GetComponent<Declares>().Name.GetComponent<Lexeme>().Token.Start <= token.Start)
                    return candidate;
        }
        return default;
    }
}
