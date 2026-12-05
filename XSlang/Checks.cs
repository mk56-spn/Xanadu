namespace XSlang;

/// <summary>
/// The checks that need no Slang (grammar.md §3): every list, image, resource or query a system's body names, directly
/// or through the plain functions and structs it reaches, is its own (its domain's) or declared in <c>reads</c> or
/// <c>writes</c>; what those name exists; a <c>merge</c> sits in a fragment block. Throws <see cref="XsError"/>.
/// </summary>
public static class Checks
{
    /// <summary>
    /// What the compiler's own names start with: the declarations and systems its tools add (the IDE's prints, checks
    /// and maps). A body may use a reserved declaration without naming it, and reserved systems run first in the frame.
    /// </summary>
    public const string Reserved = "xanadu";

    public static bool IsReserved(string name) => name.StartsWith(Reserved, System.StringComparison.Ordinal);

    public static void Run(XsProgram program)
    {
        Dictionary<string, Declaration> declared = [];
        foreach (Declaration declaration in program.Items.OfType<Declaration>())
        {
            if (!declared.TryAdd(declaration.Name, declaration))
                throw new XsError(Label(program, declaration), declaration.Line, $"{declaration.Name} is declared twice");
        }

        foreach (ImageItem image in program.Items.OfType<ImageItem>())
        {
            if (image.Previous is { } source && declared.GetValueOrDefault(source) is not ImageItem)
                throw new XsError(Label(program, image), image.Line, $"[History] names an image, and {source} isn't one");
        }

        foreach (XsFile file in program.Files)
        {
            foreach (SystemItem system in file.Items.OfType<SystemItem>())
                CheckSystem(program, file, system, declared);
        }
    }

    /// <summary>The declared names a system's body reaches: its own words, and those of every plain item it names, all the way down.</summary>
    public static HashSet<string> Reached(XsProgram program, XsFile file, SystemItem system)
    {
        Dictionary<string, (XsFile File, SlangItem Item)> named = [];
        foreach (XsFile each in program.Files)
        {
            foreach (SlangItem item in each.Items.OfType<SlangItem>())
            {
                if (item.Name is { } name)
                    named.TryAdd(name, (each, item));
            }
        }

        HashSet<string> words = [], seen = [];
        Queue<(XsFile File, Span At)> left = new([(file, system.Body)]);
        while (left.TryDequeue(out var next))
        {
            foreach (Token token in Words(next.File, next.At))
            {
                if (!words.Add(token.Text))
                    continue;
                if (named.TryGetValue(token.Text, out var reached) && seen.Add(token.Text))
                    left.Enqueue((reached.File, reached.Item.At));
            }
        }

        return words;
    }

    private static void CheckSystem(XsProgram program, XsFile file, SystemItem system, Dictionary<string, Declaration> declared)
    {
        string label = file.Label;
        foreach (string name in system.Reads.Concat(system.Writes))
        {
            if (!declared.ContainsKey(name))
                throw new XsError(label, system.Line, $"{system.Name} reads or writes {name}, which isn't a list, image, resource, block or query of the stack");
        }

        if (system.Writes.FirstOrDefault(name => declared[name] is InboxItem) is { } handed)
            throw new XsError(label, system.Line, $"{handed} is an inbox: the host writes it, so {system.Name} reads it");
        if (system.Writes.Append(system.Domain is PixelDomain over ? over.Image : "").FirstOrDefault(name => declared.GetValueOrDefault(name) is ImageItem { View: true }) is { } viewed)
            throw new XsError(label, system.Line, $"{viewed} is a [View]: the host draws it, so {system.Name} reads it");

        if (system.LaunchedBy is { } commands && (system.Repeat is not null || system.When is not null || system.Draws || system.Group is not null))
            throw new XsError(label, system.Line, $"{system.Name} is launched by {commands}: the GPU picks it, so it takes no repeat or when, and picked draws and world systems aren't built");
        if (system.LaunchedBy is { } named && declared.GetValueOrDefault(named) is not BlockItem { Type: "Commands" })
            throw new XsError(label, system.Line, $"{system.Name} is launched by {named}, which isn't a block Commands of the stack");
        if (system.Repeat is not null && (system.Domain is not (OnceDomain or IndexDomain) || system.Draws || system.Group is not null))
            throw new XsError(label, system.Line, $"{system.Name} repeats, which is built for systems over numbers (once, each i < n) outside the world's groups");

        if (system.Domain is HostCopiesDomain && !system.Draws)
            throw new XsError(label, system.Line, $"{system.Name}'s copies are given by the host, which is for draws: count a system's threads with each i < n");
        if (system.Domain is IndexDomain { Groups: true } && system.Draws)
            throw new XsError(label, system.Line, $"{system.Name} draws: its copies are each i < n, not groups");

        if (system.Own is { } own && !declared.ContainsKey(own))
            throw new XsError(label, system.Line, $"{system.Name} runs over {own}, which isn't declared");
        if (system.Domain is EntityDomain { Query: { } query } && declared.GetValueOrDefault(query) is not QueryItem)
            throw new XsError(label, system.Line, $"{system.Name} runs over {query}, which isn't a query");
        HashSet<string> allowed = [.. system.Reads, .. system.Writes];
        if (system.Own is { } mine)
            allowed.Add(mine);
        if (system.Domain is EntityDomain { Query: { } listed })
            allowed.Add(listed);
        HashSet<string> reached = Reached(program, file, system);
        if (system.Domain is IndexDomain counted)
            reached.UnionWith(Lexer.Read(counted.Count + " " + counted.Most, label).Where(token => token.IsWord).Select(token => token.Text));
        foreach (string name in reached)
        {
            if (declared.ContainsKey(name) && !allowed.Contains(name) && !IsReserved(name))
                throw new XsError(label, system.Line,
                    $"{system.Name} uses {name} without saying so: add reads {name} (or writes {name}) to its header");
        }

        Span[] fragments = [.. system.Statements.Where(statement => statement.Kind == StatementKind.Fragment).Select(statement => FragmentBlock(file, statement))];
        foreach (Statement merge in system.Statements.Where(statement => statement.Kind == StatementKind.Merge))
        {
            if (!fragments.Any(block => block.Start <= merge.At.Start && merge.At.End <= block.End))
                throw new XsError(label, merge.Line, "merge hands a fragment to the merger, so it belongs in an each fragment block");
        }
    }

    /// <summary>The span from an <c>each fragment</c> to the end of the block after it.</summary>
    private static Span FragmentBlock(XsFile file, Statement fragment)
    {
        int k = 0;
        while (k < file.Tokens.Count && file.Tokens[k].Start < fragment.At.Start)
            k++;
        while (k < file.Tokens.Count && !file.Tokens[k].Is("{"))
            k++;
        var cursor = new Cursor(file.Tokens, file.Label) { At = k };
        Span inside = cursor.Block();
        return new Span(fragment.At.Start, inside.End);
    }

    /// <summary>The words in a span of a file, but not those after a <c>.</c> (a field, not a name).</summary>
    private static IEnumerable<Token> Words(XsFile file, Span at)
    {
        for (int k = 0; k < file.Tokens.Count; k++)
        {
            Token token = file.Tokens[k];
            if (token.Start >= at.Start && token.End <= at.End && token.IsWord && !(k > 0 && file.Tokens[k - 1].Is(".")))
                yield return token;
        }
    }

    private static string Label(XsProgram program, Item item) =>
        program.Files.First(file => file.Items.Contains(item)).Label;
}
