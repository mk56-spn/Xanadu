namespace XSlang.Frames;

/// <summary>What a function is (§5.1): a list, a system a list calls, a look, or a helper code calls.</summary>
public enum FunctionRole
{
    List,
    System,
    Look,

    /// <summary>Shapes what looks draw: a function over a <c>Meshlet</c>, a <c>Corner</c> or a <c>GridPoint</c>.</summary>
    Geometry,
    Helper,
}

/// <summary>One module of a program: one file, the name it gives itself, and the modules it uses.</summary>
/// <param name="Aliases">Each <c>using … as alias</c>: the alias and the module it names.</param>
/// <param name="Open">Each <c>using …</c> without an alias: its public names are reached unqualified.</param>
public sealed record FrameModule(string Name, XsFile File, IReadOnlyDictionary<string, string> Aliases, IReadOnlyList<string> Open)
{
    /// <summary>The file; once the program is sound, its text without the aliases (<see cref="FrameAliases"/>) and with its string literals named.</summary>
    public XsFile File { get; internal set; } = File;

    /// <summary>The constants its string literals became (<see cref="FrameStrings"/>).</summary>
    internal IReadOnlyList<NamedString> Strings { get; set; } = [];

    /// <summary>Token indices in <see cref="File"/> that refer to a module alias rather than a variable, parameter, or field.</summary>
    public HashSet<int> AliasTokens { get; } = [];

    /// <summary>Whether token <paramref name="tokenIndex"/> in <see cref="File"/> is a resolved module alias.</summary>
    public bool IsAliasAt(int tokenIndex) => AliasTokens.Contains(tokenIndex);
}

/// <summary>A function, where it is, and what the model made of it.</summary>
public sealed class FrameFunction(FunctionItem item, FrameModule module)
{
    public FunctionItem Item => item;

    public FrameModule Module => module;

    public string Name => item.Name;

    /// <summary><c>module.Name</c>, as errors and call paths show it.</summary>
    public string Path => $"{module.Name}.{item.Name}";

    public FunctionRole Role { get; internal set; } = FunctionRole.Helper;

    /// <summary>Whether it runs after the frame, to draw: a look or geometry.</summary>
    public bool Draws => Role is FunctionRole.Look or FunctionRole.Geometry;

    /// <summary>What an error calls it when it draws.</summary>
    internal string Noun => Role == FunctionRole.Geometry ? "geometry" : "a look";

    /// <summary>A system's or a look's shape: what it runs over and what each parameter is; null for a list or a helper.</summary>
    public SystemShape? Shape { get; internal set; }

    /// <summary>
    /// The commands its body gives (§5.5): each <c>cmd.Verb(…)</c> and its arguments. A system's own, not its helpers'.
    /// </summary>
    public IReadOnlyList<FrameCommand> Commands { get; } = FrameCommand.In(item, module.File.Tokens);

    /// <summary>The functions of its module with its name, itself too: helpers may share one when their parameters differ (§5.1).</summary>
    internal List<FrameFunction> Overloads { get; private set; } = [];

    /// <summary>Adds this function to the overloads of <paramref name="first"/>. False if one of them has the same parameters.</summary>
    internal bool TryAddOverload(FrameFunction first)
    {
        if (first.Overloads.Any(f => f.Signature == Signature))
            return false;
        Overloads = first.Overloads;
        Overloads.Add(this);
        return true;
    }

    /// <summary>Its parameters' types, or its parameters as written when it has one no system could take.</summary>
    private string Signature => item.Params is { } taken ? string.Join(", ", taken.Select(p => p.Array ? $"{p.Type}[]" : p.Type))
        : module.File.Text[item.At.Start..item.Body.Start];

    /// <summary>Where its body names a singleton (<see cref="SingletonUses"/>).</summary>
    internal IReadOnlyList<SingletonUse> Singletons { get; set; } = [];

    /// <summary>Whether it runs on many threads: its own system does, or one that calls it as a helper.</summary>
    internal bool Many { get; set; }

    /// <summary>The lists that call it.</summary>
    public List<FrameFunction> CalledByLists { get; } = [];

    /// <summary>The systems and helpers that call it as code.</summary>
    public List<FrameFunction> CalledByCode { get; } = [];

    /// <summary>Where its body says a parameter's name: the tokens.</summary>
    internal IEnumerable<int> Uses(ParamUse use)
    {
        IReadOnlyList<Token> tokens = module.File.Tokens;
        for (int k = item.BodyTokens.Start.Value; k < item.BodyTokens.End.Value; k++)
            if (tokens[k].Is(use.Param.Name!) && !tokens[k - 1].Is(".") && !tokens[k - 1].Is("->"))
                yield return k;
    }

    /// <summary>One of its settings in square brackets, such as <c>[Blend(Add)]</c>; null without it.</summary>
    internal XsAttribute? Setting(string name) => item.AttributeList.FirstOrDefault(a => a.Name == name);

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
    private readonly List<XsError> _warnings = [];
    private readonly Dictionary<string, FrameModule> _modules = [];
    private readonly Dictionary<(string Module, string Name), FrameFunction> _functions = [];
    private readonly Dictionary<(string Module, string Name), FrameType> _types = [];
    private readonly Dictionary<(string Module, string Name), bool> _members = [];

    public IReadOnlyList<FrameModule> Modules { get; }

    /// <summary>Every function, module by module in file order.</summary>
    public IReadOnlyList<FrameFunction> Functions { get; }

    public IReadOnlyList<XsError> Problems => _problems;

    public IReadOnlyList<XsError> Warnings => _warnings;

    /// <summary>The world's <c>Frame</c>; null for a program with none (a library opened alone).</summary>
    public FrameFunction? Frame { get; private set; }

    /// <summary>Each module's <c>Start</c>, in module order.</summary>
    public IReadOnlyList<FrameFunction> Starts { get; private set; } = [];

    /// <summary>What each engine module has ready before <c>Frame</c> (§6): its <c>BeforeFrame</c>, in module order.</summary>
    internal IReadOnlyList<FrameFunction> Before { get; private set; } = [];

    /// <summary>The world's <c>FixedStep</c> (§7.1); null for a program that only has a <c>Frame</c>.</summary>
    internal FrameFunction? Step { get; private set; }

    /// <summary>What each engine module has ready before a <c>FixedStep</c>: its <c>BeforeStep</c>, in module order.</summary>
    internal IReadOnlyList<FrameFunction> BeforeSteps { get; private set; } = [];

    /// <summary>What each engine module does once a frame before any step, whether or not one is due: its <c>BeforeSteps</c>.</summary>
    internal IReadOnlyList<FrameFunction> Aheads { get; private set; } = [];

    /// <summary>The engine's <c>BeforeSteps</c>, flattened; null without a <c>FixedStep</c> or any of them.</summary>
    public FlatRow? AheadRow { get; private set; }

    /// <summary>The engine's <c>BeforeStep</c>s, then <c>FixedStep</c>, flattened: everything in it is under the test of a step being due. Null without a <c>FixedStep</c>.</summary>
    public FlatRow? StepRow { get; private set; }

    /// <summary>How many steps a second; 0 without a <c>FixedStep</c>.</summary>
    public int StepRate { get; private set; }

    /// <summary>The engine's <c>BeforeFrame</c>s, then <c>Frame</c>, flattened into calls and tests (§8); null without a <c>Frame</c>.</summary>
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
        FrameAliases.Resolve(program);
        foreach (FrameFunction function in program.Functions)
            function.Singletons = SingletonUses.In(program, function);
        FrameRoles.Assign(program);
        FramePrefabs.Check(program);
        foreach (FrameFunction function in program.Functions)
        {
            FrameCommands.Check(program, function);
            FrameSingletons.Check(program, function);
            FrameChanges.Check(program, function);
            if (function.Role == FunctionRole.List)
                FrameConditions.Check(program, function);
            else if (function.Role is FunctionRole.System or FunctionRole.Look or FunctionRole.Geometry && function.Shape is not null)
            {
                SingletonWrites.Check(program, function);
                ReadOnlyWrites.Check(program, function);
                FramePrefabs.Check(program, function);
                FrameEvents.Check(program, function);
                FrameLooks.Check(program, function);
                FrameGeometry.Check(program, function);
            }
        }

        (program.FrameRow, program.AheadRow, program.StepRow, program.StartRows) = FrameFlattener.Of(program);
        program.StepRate = program.Step is { } fixedStep ? FrameClock.Rate(program, fixedStep) : 0;
        var streams = new FrameStreams(program);
        foreach (FlatRow row in program.StartRows.Prepend(program.StepRow).Prepend(program.AheadRow).Prepend(program.FrameRow).OfType<FlatRow>())
            streams.Check(row);
        streams.CheckSteps();
        foreach (FlatRow row in new[] { program.StepRow, program.FrameRow }.OfType<FlatRow>())
            new FrameLateReads(program).Check(row);
        foreach (FrameModule module in program.Modules)
        {
            FrameAliases.Check(program, module);
            FrameStrings.Check(program, module);
        }

        FrameNames.Check(program);
        var strings = new FrameStrings(program);
        if (program.Problems.Count == 0)
            foreach (FrameModule module in program.Modules)
            {
                (string text, module.Strings) = strings.Named(module, FrameAliases.Blanked(module));
                module.File = module.File with { Text = text };
            }

        return program;
    }

    internal static FrameModule Module(XsFile file)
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
        if (item is not (ModuleItem or ImportItem))
            foreach (string member in FrameScopes.Names(item, module.File))
                _members[(module.Name, member)] = _members.GetValueOrDefault((module.Name, member)) || item.Exported;
        if (item is FunctionItem function)
        {
            var declared = new FrameFunction(function, module);
            _functions.TryAdd((module.Name, function.Name), declared);
            if (declared.TryAddOverload(_functions[(module.Name, function.Name)]))
                functions.Add(declared);
            else
                Problem(module, function.Line, $"{function.Name} is declared twice in {module.Name}");
            return;
        }

        if (FrameTypes.Name(item, module.File.Text) is not { } name)
            return;
        TypeKind kind = FrameTypes.Of(item) ?? FrameTypes.SlangKind((SlangItem)item, module.File.Text)!.Value;
        if (FrameTypes.IsStream(name) || FrameTypes.BuiltIn(name) is not null || FrameEngine.Type(name) is not null)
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

    internal void Warn(FrameModule module, int line, string message)
    {
        string label = module.File.Label;
        if (!_warnings.Any(w => w.Label == label && w.Line == line && w.Problem == message))
            _warnings.Add(new XsError(label, line, message));
    }

    internal void SetRoots(FrameFunction? frame, List<FrameFunction> starts, List<FrameFunction> before, FrameFunction? step, List<FrameFunction> beforeSteps, List<FrameFunction> aheads)
    {
        (Step, BeforeSteps, Aheads) = (step, beforeSteps, aheads);
        Before = before;
        Frame = frame;
        Starts = starts;
    }

    /// <summary>
    /// The function a call from <paramref name="from"/> names: <c>alias.Name</c> in the module the alias names (public
    /// only), or <c>Name</c> in its own module, then among the public names of the modules it uses without an alias. Of
    /// helpers that share the name, the first: Slang picks among them by their parameters.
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

    /// <summary>Whether <paramref name="module"/> has a top-level declaration <paramref name="name"/> it doesn't make public.</summary>
    internal bool Hides(string module, string name) => _members.TryGetValue((module, name), out bool exported) && !exported;

    /// <summary>Whether <paramref name="module"/> declares <paramref name="name"/> at top level, public or not.</summary>
    internal bool Declares(string module, string name) => _members.ContainsKey((module, name));

    /// <summary>Whether <paramref name="module"/> exports <paramref name="name"/>.</summary>
    internal bool Exports(string module, string name) => _members.TryGetValue((module, name), out bool exported) && exported;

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
        if (FrameEngine.Type(written) is { } engine)
            return engine;
        foreach (string module in from.Open)
            if (_types.TryGetValue((module, written), out FrameType? used) && used.Item!.Exported)
                return used;
        return _types.GetValueOrDefault((FrameClock.Module, written)) ?? _types.GetValueOrDefault((FrameStates.Module, written));
    }

    /// <summary>The component or relation a function <paramref name="written"/> names returns, seen from <paramref name="from"/>; null when it names none that does.</summary>
    internal FrameType? Returned(FrameModule from, string written)
    {
        int dot = written.IndexOf('.');
        return Resolve(from, dot < 0 ? null : written[..dot], written[(dot + 1)..]) is { } function
            && Type(function.Module, function.Item.Return) is { Kind: TypeKind.Component or TypeKind.Relation } type ? type : null;
    }

    /// <summary>The module that declares a type: one of the program's, or the engine's own.</summary>
    internal FrameModule ModuleOf(FrameType type) => _modules.TryGetValue(type.Module!, out FrameModule? module) ? module : FrameEngine.Module;

    /// <summary>The file text a module's items point into.</summary>
    internal static string Text(FrameModule module) => module.File.Text;
}
