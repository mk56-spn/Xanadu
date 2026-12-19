namespace XSlang.Frames;

/// <summary>
/// §5.3: a condition reads what a system could: its list's singletons, uniforms, constants, enums, a loop's counter,
/// <c>Count&lt;T&gt;()</c> of a component, tag or prefab, and at most one system's result (<see cref="FrameCalls"/>).
/// </summary>
internal static class FrameConditions
{
    public static void Check(FrameProgram program, FrameFunction list)
    {
        if (list.Item.List is not { } body)
            return;
        HashSet<string> known = [.. list.Item.Params?.Select(p => p.Name!).Where(n => n is not null) ?? []];
        known.UnionWith(FrameRoles.Statements(body.Statements).OfType<ForStatement>().Select(f => f.Counter));
        known.UnionWith(Declared(program, list.Module));
        foreach (Condition condition in FrameRoles.Statements(body.Statements).Select(Of).OfType<Condition>())
            Check(program, list, condition, known);
    }

    private static Condition? Of(ListStatement statement) => statement switch
    {
        IfStatement s => s.Condition,
        SwitchStatement s => s.Value,
        _ => null,
    };

    /// <summary>The names a module's conditions may read: its own uniforms and plain Slang (constants, enums), and those of the modules it opens.</summary>
    private static IEnumerable<string> Declared(FrameProgram program, FrameModule module)
    {
        IEnumerable<Item> items = module.File.Items;
        foreach (string open in module.Open)
            if (program.Modules.FirstOrDefault(m => m.Name == open) is { } used)
                items = items.Concat(used.File.Items.Where(i => i.Exported));
        foreach (Item item in items)
        {
            if (item is UniformItem u)
                yield return u.Name;
            else if (item is SlangItem { Name: { } name })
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
            if (!token.IsWord || member || token.Text is "true" or "false")
                continue;
            if (token.Is("Count") && k + 4 < tokens.Count && tokens[k + 1].Is("<") && tokens[k + 3].Is(">"))
            {
                string counted = tokens[k + 2].Text;
                if (program.Type(list.Module, counted)?.Kind is not (TypeKind.Component or TypeKind.Tag or TypeKind.Prefab))
                    program.Problem(list.Module, condition.Line, $"{list.Name}: Count<{counted}>() counts entities with a component, tag or prefab; {counted} is none");
                k += 3;
                continue;
            }

            bool call = k + 1 < tokens.Count && tokens[k + 1].Is("(");
            bool aliased = k + 1 < tokens.Count && tokens[k + 1].Is(".") && list.Module.Aliases.ContainsKey(token.Text);
            if (call || aliased || known.Contains(token.Text))
                continue;
            program.Problem(list.Module, condition.Line,
                $"{list.Name}: '{condition.Text}' reads {token.Text}; a condition reads singletons, uniforms, constants, loop counters, Count<T>() and one system's result (§5.3)");
        }
    }
}
