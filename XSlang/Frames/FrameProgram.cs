namespace XSlang.Frames;

/// <summary>What a function is (§5.1): a list, a system a list calls, a look, or a helper code calls.</summary>
public enum FunctionRole
{
    List,
    System,
    Look,
    Helper,
}

/// <summary>One module of a program: one file, the name it gives itself, and the modules it uses.</summary>
/// <param name="Aliases">Each <c>use … as alias</c>: the alias and the module it names.</param>
/// <param name="Open">Each <c>use …</c> without an alias: its public names are reached unqualified.</param>
public sealed record FrameModule(string Name, XsFile File, IReadOnlyDictionary<string, string> Aliases, IReadOnlyList<string> Open);

/// <summary>A function, where it is, and what the model made of it.</summary>
public sealed class FrameFunction(FunctionItem item, FrameModule module)
{
    public FunctionItem Item => item;

    public FrameModule Module => module;

    public string Name => item.Name;

    /// <summary><c>module.Name</c>, as errors and call paths show it.</summary>
    public string Path => $"{module.Name}.{item.Name}";

    public FunctionRole Role { get; internal set; } = FunctionRole.Helper;

    /// <summary>A system's or a look's shape: what it runs over and what each parameter is; null for a list or a helper.</summary>
    public SystemShape? Shape { get; internal set; }

    /// <summary>
    /// The commands its body gives (§5.5): each <c>cmd.Verb(…)</c>, with the event a <c>cmd.Send(Event(…))</c> sends (or
    /// the type another verb names first). A system's own, not its helpers'.
    /// </summary>
    public IReadOnlyList<FrameCommand> Commands { get; } = FrameCommand.In(item);

    /// <summary>The lists that call it.</summary>
    public List<FrameFunction> CalledByLists { get; } = [];

    /// <summary>The systems and helpers that call it as code.</summary>
    public List<FrameFunction> CalledByCode { get; } = [];

    public override string ToString() => Path;
}

/// <summary>
/// A Spine program in the frame-list syntax (Docs/xslang/frame-lists.md §5–§6): its modules, every function sorted into
/// lists, systems, looks and helpers, each system's shape, and every problem found. Flattening <c>Frame</c> into calls
/// and checking their order is the next layer's.
/// </summary>
public sealed class FrameProgram
{
    private readonly List<XsError> _problems = [];
    private readonly Dictionary<string, FrameModule> _modules = [];
    private readonly Dictionary<(string Module, string Name), FrameFunction> _functions = [];
    private readonly Dictionary<(string Module, string Name), FrameType> _types = [];

    public IReadOnlyList<FrameModule> Modules { get; }

    /// <summary>Every function, module by module in file order.</summary>
    public IReadOnlyList<FrameFunction> Functions { get; }

    public IReadOnlyList<XsError> Problems => _problems;

    /// <summary>The world's <c>Frame</c>; null for a program with none (a library opened alone).</summary>
    public FrameFunction? Frame { get; private set; }

    /// <summary>Each module's <c>Start</c>, in module order.</summary>
    public IReadOnlyList<FrameFunction> Starts { get; private set; } = [];

    /// <summary><c>Frame</c> flattened into its calls and tests (§8); null without a <c>Frame</c>.</summary>
    public FlatRow? FrameRow { get; private set; }

    /// <summary>Each <c>Start</c> flattened, libraries' first, dependencies before what uses them (§7).</summary>
    public IReadOnlyList<FlatRow> StartRows { get; private set; } = [];

    private FrameProgram(IEnumerable<(string Label, string Text)> files)
    {
        List<FrameModule> modules = [];
        List<FrameFunction> functions = [];
        foreach ((string label, string text) in files)
        {
            XsFile file = FrameParser.ParseFile(label, text, _problems);
            FrameModule module = Module(file);
            if (!_modules.TryAdd(module.Name, module))
            {
                Problem(file.Label, 1, $"module {module.Name} is declared twice");
                continue;
            }

            modules.Add(module);
            foreach (Item item in file.Items)
                Declare(module, item, functions);
        }

        Modules = modules;
        Functions = functions;
    }

    /// <summary>The program in these files, read, sorted and checked; its <see cref="Problems"/> say what is wrong.</summary>
    public static FrameProgram Of(IEnumerable<(string Label, string Text)> files)
    {
        var program = new FrameProgram(files);
        FrameRoles.Assign(program);
        foreach (FrameFunction function in program.Functions)
        {
            if (function.Role == FunctionRole.List)
                FrameConditions.Check(program, function);
            else if (function.Role == FunctionRole.System)
                SingletonWrites.Check(program, function);
        }

        (program.FrameRow, program.StartRows) = FrameFlattener.Of(program);
        var streams = new FrameStreams(program);
        foreach (FlatRow row in program.StartRows.Prepend(program.FrameRow).OfType<FlatRow>())
            streams.Check(row);
        return program;
    }

    private static FrameModule Module(XsFile file)
    {
        string name = file.Items.OfType<ModuleItem>().FirstOrDefault()?.Name ?? System.IO.Path.GetFileNameWithoutExtension(file.Label);
        Dictionary<string, string> aliases = [];
        List<string> open = [];
        foreach (ImportItem use in file.Items.OfType<ImportItem>())
        {
            if (use.Alias is { } alias)
                aliases[alias] = use.Module;
            else
                open.Add(use.Module);
        }

        return new FrameModule(name, file, aliases, open);
    }

    private void Declare(FrameModule module, Item item, List<FrameFunction> functions)
    {
        if (item is FunctionItem function)
        {
            var declared = new FrameFunction(function, module);
            if (_functions.TryAdd((module.Name, function.Name), declared))
                functions.Add(declared);
            else
                Problem(module, function.Line, $"{function.Name} is declared twice in {module.Name}");
            return;
        }

        if (FrameTypes.Name(item, module.File.Text) is not { } name)
            return;
        TypeKind kind = FrameTypes.Of(item) ?? FrameTypes.SlangKind((SlangItem)item, module.File.Text)!.Value;
        if (FrameTypes.BuiltIn(name) is not null)
            Problem(module, item.Line, $"{name} is the engine's: name it something else");
        else if (!_types.TryAdd((module.Name, name), new FrameType(name, kind, module.Name, item)))
            Problem(module, item.Line, $"{name} is declared twice in {module.Name}");
    }

    internal void Problem(FrameModule module, int line, string message) => Problem(module.File.Label, line, message);

    /// <summary>A problem, once: a list flattened in two places finds the same one twice.</summary>
    internal void Problem(string label, int line, string message)
    {
        if (!_problems.Any(p => p.Label == label && p.Line == line && p.Problem == message))
            _problems.Add(new XsError(label, line, message));
    }

    internal void SetRoots(FrameFunction? frame, List<FrameFunction> starts)
    {
        Frame = frame;
        Starts = starts;
    }

    /// <summary>
    /// The function a call from <paramref name="from"/> names: <c>alias.Name</c> in the module the alias names (public
    /// only), or <c>Name</c> in its own module, then among the public names of the modules it uses without an alias.
    /// </summary>
    public FrameFunction? Resolve(FrameModule from, string? alias, string name)
    {
        if (alias is not null)
            return from.Aliases.TryGetValue(alias, out string? module) && _functions.TryGetValue((module, name), out FrameFunction? aliased)
                && aliased.Item.Exported ? aliased : null;
        if (_functions.TryGetValue((from.Name, name), out FrameFunction? own))
            return own;
        foreach (string module in from.Open)
            if (_functions.TryGetValue((module, name), out FrameFunction? used) && used.Item.Exported)
                return used;
        return null;
    }

    /// <summary>What <paramref name="written"/> names, seen from <paramref name="from"/>, the same way <see cref="Resolve"/> finds a function.</summary>
    public FrameType? Type(FrameModule from, string written)
    {
        if (FrameTypes.BuiltIn(written) is { } builtIn)
            return new FrameType(written, builtIn, null, null);
        int dot = written.IndexOf('.');
        if (dot > 0)
            return from.Aliases.TryGetValue(written[..dot], out string? module) && _types.TryGetValue((module, written[(dot + 1)..]), out FrameType? aliased)
                && aliased.Item!.Exported ? aliased : null;
        if (_types.TryGetValue((from.Name, written), out FrameType? own))
            return own;
        foreach (string module in from.Open)
            if (_types.TryGetValue((module, written), out FrameType? used) && used.Item!.Exported)
                return used;
        return null;
    }

    /// <summary>The file text a module's items point into.</summary>
    internal static string Text(FrameModule module) => module.File.Text;
}

/// <summary>One <c>cmd.Verb(…)</c> in a body: it lands when its call ends, before the next call starts (§5.5).</summary>
/// <param name="Subject">The type its first argument constructs (<c>cmd.Send(Judged(…))</c>: <c>Judged</c>); null otherwise.</param>
public sealed record FrameCommand(string Verb, string? Subject, int Line)
{
    /// <summary>The commands in a function's body, in order.</summary>
    public static IReadOnlyList<FrameCommand> In(FunctionItem item)
    {
        List<FrameCommand> commands = [];
        IReadOnlyList<FoundCall> calls = item.Calls;
        for (int k = 0; k < calls.Count; k++)
        {
            if (calls[k].Alias != "cmd")
                continue;
            // The constructor right inside the parentheses: cmd . Send ( Judged (
            string? subject = k + 1 < calls.Count && calls[k + 1].Alias is null && calls[k + 1].Token == calls[k].Token + 2 ? calls[k + 1].Name : null;
            commands.Add(new FrameCommand(calls[k].Name, subject, calls[k].Line));
        }

        return commands;
    }
}
