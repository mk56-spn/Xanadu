namespace XSlang.Frames;

/// <summary>
/// §5.3: a condition reads what a system could: singletons, uniforms, inboxes, constants, enums, a loop's counter,
/// <c>Count&lt;T&gt;()</c> of a component, tag or prefab, helpers given any of them, and at most one system's result (<see cref="FrameCalls"/>).
/// </summary>
internal static class FrameConditions
{
    public static void Check(FrameProgram program, FrameFunction list)
    {
        if (list.Item.List is not { } body)
            return;
        HashSet<string> known = [.. FrameRoles.Statements(body.Statements).OfType<ForStatement>().Select(f => f.Counter)];
        known.UnionWith(Declared(program, list.Module));
        foreach (Condition condition in FrameRoles.Conditions(list))
            Check(program, list, condition, known);
    }

    /// <summary>The names a module's conditions may read: its own uniforms, inboxes, pools and plain Slang (constants, enums), and those of the modules it opens.</summary>
    private static IEnumerable<string> Declared(FrameProgram program, FrameModule module)
    {
        IEnumerable<(FrameModule Owner, Item Item)> items = module.File.Items.Select(i => (module, i));
        foreach (string open in module.Open)
            if (program.Modules.FirstOrDefault(m => m.Name == open) is { } used)
                items = items.Concat(used.File.Items.Where(i => i.Exported).Select(i => (used, i)));
        foreach ((FrameModule owner, Item item) in items)
        {
            if (item is UniformItem u)
                yield return u.Name;
            else if (item is InboxItem inbox)
                yield return inbox.Name;
            else if (item is PoolItem pool)
                yield return pool.Name;
            else if (item is DeliveryItem delivery)
                yield return delivery.Name;
            else if (item is RequestItem request)
                yield return request.Name;
            else if (item is SlangItem)
                foreach (string name in FrameScopes.Names(item, owner.File))
                    yield return name;
        }
    }

    private static void Check(FrameProgram program, FrameFunction list, Condition condition, HashSet<string> known)
    {
        List<Token> tokens = Lexer.Read(condition.Text, list.Module.File.Label, []);
        for (int k = 0; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            bool member = k > 0 && tokens[k - 1].Is(".");
            if (!token.IsWord || member || token.Text is "true" or "false" or "time" or "gameTime" or "dt" or "frameIndex" or "screenSize")
                continue;
            if (token.Is("Count") && k + 1 < tokens.Count && tokens[k + 1].Is("<"))
            {
                int close = tokens.FindIndex(k + 2, t => t.Is(">"));
                if (close > k + 2)
                {
                    string counted = string.Concat(tokens.Skip(k + 2).Take(close - k - 2).Select(t => t.Text));
                    if (program.Type(list.Module, counted)?.Kind is not (TypeKind.Component or TypeKind.Tag or TypeKind.Prefab or TypeKind.Relation))
                        program.Problem(list.Module, condition.Line, $"{list.Name}: Count<{counted}>() counts entities with a component, tag or prefab, or the rows of a relation; {counted} is none");
                    k = close;
                    continue;
                }
            }

            bool call = k + 1 < tokens.Count && tokens[k + 1].Is("(");
            bool aliased = k + 1 < tokens.Count && tokens[k + 1].Is(".") && list.Module.Aliases.ContainsKey(token.Text);
            if (call || aliased || known.Contains(token.Text) || SingletonUses.At(program, list.Module, tokens, k) is not null)
                continue;
            program.Problem(list.Module, condition.Line,
                $"{list.Name}: '{condition.Text}' reads {token.Text}; a condition reads singletons, uniforms, inboxes, constants, loop counters, Count<T>() and one system's result (§5.3)");
        }
    }
}
