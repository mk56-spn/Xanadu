using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// Lowers a flattened program to <see cref="SpineIr"/>:
/// - each call becomes a Doll 1 system of its own, chained in row order, with the numbers its list passes as constants;
/// - each test becomes a one-thread system that writes its gate word, then works out again the args of the batched
///   calls it is the innermost test of;
/// - each call's branch becomes its <see cref="SpineDoll1System.Gate"/>;
/// - each call of a system that returns something has a result word, cleared when its row starts.
/// Gate and result words share one buffer, <see cref="Words"/>. A singleton with fields is a struct in a buffer of one row.
/// </summary>
/// <param name="names">What each name written apart stands for (<see cref="FrameNames"/>).</param>
internal sealed class FrameLowering(FrameProgram program, IReadOnlyDictionary<string, PackageNameRef> names)
{
    /// <summary>The buffer of the frame's gate words, then its result words.</summary>
    public const string Words = "_spineFrameWords";

    /// <summary>What an enum result reads before its call runs: no case's value, so only <c>default</c> is open.</summary>
    private const string NoEnum = "0xFFFFFFFFu";

    private readonly Dictionary<FrameModule, FrameAppendix> _appendices = [];
    private readonly Dictionary<FrameModule, List<Item>> _generated = [];
    private readonly Dictionary<FlatTest, int> _tests = [];
    private readonly Dictionary<FlatCall, int> _results = [];
    private readonly HashSet<int> _gated = [];

    /// <summary>How many calls each system has.</summary>
    private readonly Dictionary<FrameFunction, int> _calls = [];
    private readonly HashSet<string> _atomics = new(StringComparer.Ordinal);
    private readonly HashSet<string> _recording = new(StringComparer.Ordinal);
    private readonly HashSet<string> _looks = new(StringComparer.Ordinal);

    /// <summary>The line each geometry function's body starts on.</summary>
    private readonly Dictionary<string, int> _geometry = new(StringComparer.Ordinal);

    /// <summary>The generated buffers that are working memory: what a frame works out again, and <c>[Scratch]</c> singletons.</summary>
    private readonly HashSet<string> _scratch = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lowered> _lowered = new(StringComparer.Ordinal);
    private readonly List<string> _row = [];
    private readonly FrameSites _sites = new();
    /// <summary>The helpers whose text is generated: they give commands or name singletons.</summary>
    private readonly Dictionary<FrameFunction, string> _helpers = [];
    private readonly Dictionary<string, int> _named = new(StringComparer.Ordinal); // Steps, by their systems' calls: a library's are named alike in every plan.

    /// <summary>What a generated system keeps that the IR builder doesn't take from an item.</summary>
    private sealed record Lowered(string? Gate, IReadOnlyList<int> GateTests, SpineStart? Start, FrameModule Module, int Line, int BodyLine, int? Test = null, string? Path = null)
    {
        public IReadOnlyList<string> Events { get; init; } = [];

        public IReadOnlyList<string> Sent { get; init; } = [];

        public uint FirstRound { get; init; }
    }

    private static string Word(int index) => $"{Words}[{index}u]";

    public SpineIr Lower(IEnumerable<(string Label, string Text)> oldSyntax, bool watch = false)
    {
        List<FlatRow> rows = [.. program.StartRows];
        if (program.FrameRow is { } frame)
            rows.Add(frame);
        Number(rows);
        foreach (FrameModule module in program.Modules)
        {
            Singletons(module);
            foreach (NamedString text in module.Strings)
                Slang(module, text.Name, text.Line, text.Constant);
        }

        if (_tests.Count + _results.Count > 0)
        {
            FrameModule home = program.Frame?.Module ?? program.Modules[0];
            Buffer(home, Words, 0, "uint", $"{_tests.Count + _results.Count}", scratch: true);
        }

        HashSet<string> grouped = Events(rows);
        foreach (FrameModule module in program.Modules)
            FirstValues(module);
        foreach (FlatRow row in rows)
            Row(row, row == program.FrameRow ? null : new SpineStart(row.Root.Module.Name));
        foreach (FrameFunction helper in program.Functions.Where(f => f.Role == FunctionRole.Helper))
            if (FrameHelpers.Text(program, helper, Atomic) is { } text)
                _helpers[helper] = text;

        List<XsFile> files = [.. oldSyntax.Select(file => Parser.ParseFile(file.Label, file.Text))];
        foreach (FrameModule module in program.Modules)
            files.Add(File(module));
        SpineIr ir = _sites.Fix(SpineIrBuilder.Build(new XsProgram(files), watch), files);
        return ir with
        {
            Row = _row,
            Modules = [.. ir.Modules.Union(program.Modules.Select(m => m.Name))],
            BufferPools = [.. ir.BufferPools.Select(p => _scratch.Contains(p.Name) ? p with { Scratch = true, SourceLabel = p.Name == Words ? "spine" : p.SourceLabel } : p)],
            Helpers = [.. ir.Helpers.Select(h => h.Name is not null && _recording.Contains(h.Name) ? h with { Records = true } : h)],
            Events = [.. ir.Events.Select(e => grouped.Contains(e.Name) ? e with { Group = FrameEvents.GroupFn(e.Name) } : e)],
            FragmentSystems = [.. ir.FragmentSystems.Select(s => _looks.Contains(s.Name) ? s with { BodyLine = s.Line } : s)],
            GeometrySystems = [.. ir.GeometrySystems.Select(s => _geometry.TryGetValue(s.Name, out int line) ? s with { BodyLine = line } : s)],
            CornerSystems = [.. ir.CornerSystems.Select(s => _geometry.TryGetValue(s.Name, out int line) ? s with { BodyLine = line } : s)],
            Doll1Systems = [.. ir.Doll1Systems.Select(s => _lowered.TryGetValue(s.Name, out Lowered? l)
                ? s with { Line = l.Line, BodyLine = l.BodyLine, SourceLabel = l.Module.File.Label, Gate = l.Gate, GateTests = l.GateTests, Start = l.Start, Test = l.Test, Path = l.Path, EventsRead = l.Events, EventsSent = l.Sent, FirstRound = l.FirstRound }
                : s)],
        };
    }

    /// <summary>Tests first, every row's, then result words: each test and each call that returns something gets a word.</summary>
    private void Number(List<FlatRow> rows)
    {
        foreach (FlatTest test in rows.SelectMany(r => r.Steps).OfType<FlatTest>())
            _tests[test] = _tests.Count;
        foreach (FlatCall call in rows.SelectMany(r => r.Calls).Where(c => c.System.Item.Return != "void"))
            _results[call] = _tests.Count + _results.Count;
        foreach (FlatCall call in rows.SelectMany(r => r.Calls).Where(c => c.Gate is not null))
            _gated.Add(_tests[call.Gate!.Test]);
        foreach (FlatCall call in rows.SelectMany(r => r.Calls)) _calls[call.System] = _calls.GetValueOrDefault(call.System) + 1;
    }

    /// <summary>A module's own items the IR builder takes, its helpers as plain Slang, and what was generated for it, over its text and the appendix.</summary>
    private XsFile File(FrameModule module)
    {
        List<Item> items = [];
        foreach (Item item in module.File.Items)
        {
            switch (item)
            {
                case FunctionItem function when program.Functions.First(f => f.Item == function) is { Role: FunctionRole.Helper } helper:
                    if (helper.Commands.Count > 0)
                        _recording.Add(helper.Name);
                    items.Add(new SlangItem(_helpers.TryGetValue(helper, out string? generated) ? Append(module, generated) : function.At, function.Line, function.Name) { Exported = function.Exported });
                    break;
                // A prefab is a tag on what it makes, and so is a singleton built as one.
                case PrefabItem or SingletonItem { Fields.Count: 0 }:
                    items.Add(new TagItem(item.At, item.Line, FrameTypes.Name(item, "")!, item.Exported, FramePrefabs.Depth(program, module, item)) { Exported = item.Exported });
                    break;
                case FunctionItem function when program.Functions.First(f => f.Item == function) is { Role: FunctionRole.Look } look:
                    Look(module, look);
                    break;
                case FunctionItem function when program.Functions.First(f => f.Item == function) is { Role: FunctionRole.Geometry } geometry:
                    Geometry(module, geometry);
                    break;
                case FunctionItem or SingletonItem:
                    break;
                case Declaration or PoolItem or UniformItem or EventItem or RelationItem:
                    items.Add(FrameAliases.RowsBlanked(module, item));
                    break;
                default:
                    items.Add(item);
                    break;
            }
        }

        items.AddRange(_generated.GetValueOrDefault(module) ?? []);
        string text = _appendices.TryGetValue(module, out FrameAppendix? appendix) ? appendix.Text : module.File.Text;
        return new XsFile(module.File.Label, text, Lexer.Read(text, module.File.Label, []), items);
    }

    private Span Append(FrameModule module, string text)
    {
        if (!_appendices.TryGetValue(module, out FrameAppendix? appendix))
            _appendices[module] = appendix = new FrameAppendix(module.File.Text);
        return appendix.Add(text);
    }

    private void Generate(FrameModule module, Item item)
    {
        if (!_generated.TryGetValue(module, out List<Item>? items))
            _generated[module] = items = [];
        items.Add(item);
    }

    /// <summary>
    /// A module's singletons: one with fields, its struct, first value and a buffer of one row that every reference reads
    /// and writes; one built as a prefab, a buffer of its entity's handle.
    /// </summary>
    private void Singletons(FrameModule module)
    {
        foreach (SingletonItem singleton in module.File.Items.OfType<SingletonItem>())
        {
            string name = singleton.Name;
            // Fields may name another module's types through its alias.
            string Code(string? written) => written is null ? "" : FrameAliases.Blanked(module, written);
            if (singleton.Fields.Count > 0)
            {
                string fields = string.Concat(singleton.Fields.Select(f => $" {Code(f.Type)} {f.Name}{(f.Size is null ? "" : $"[{Code(f.Size)}]")};"));
                Slang(module, name, singleton.Line, $"struct {name} {{{fields} }};");
                string sets = string.Concat(singleton.Fields.Where(f => f.Initial is not null).Select(f =>
                    $" {{ {Code(f.Type)} _v{(f.Size is null ? "" : $"[{Code(f.Size)}]")} = {Code(f.Initial)}; _s.{f.Name} = _v; }}"));
                Slang(module, FrameSingletons.First(name), singleton.Line, $"{name} {FrameSingletons.First(name)}() {{ {name} _s = ({name})0;{sets} return _s; }}");
            }

            Buffer(module, FrameSingletons.Buffer(name), singleton.Line, singleton.Fields.Count > 0 ? name : "Entity", "1", singleton.Scratch);
        }
    }

    private void Slang(FrameModule module, string name, int line, string text)
    {
        Span at = Append(module, text);
        _sites.Add(module, at, line, keepsLines: false);
        Generate(module, new SlangItem(at, line, name));
    }

    private void Buffer(FrameModule module, string name, int line, string type, string rows, bool scratch = false)
    {
        if (scratch)
            _scratch.Add(name);
        Generate(module, new PoolItem(Append(module, $"// {name}"), line, PoolKind.Buffer, name, "1", new Dictionary<string, string> { ["type"] = type, ["rows"] = rows }));
    }

    /// <summary>What an entity's events need: for each event some call reads so, its rows by entity and the functions over them.</summary>
    private HashSet<string> Events(IEnumerable<FlatRow> rows)
    {
        HashSet<string> grouped = new(StringComparer.Ordinal);
        foreach (ParamUse use in rows.SelectMany(r => r.Calls).SelectMany(c => c.System.Shape!.Params).Where(p => p.Role == ParamRole.Events))
        {
            if (!grouped.Add(use.Type!.Name))
                continue;
            FrameModule home = program.ModuleOf(use.Type);
            var e = (EventItem)use.Type.Item!;
            Buffer(home, FrameEvents.Buffer(e.Name), e.Line, "uint2", e.Capacity ?? $"{SpineEvent.DefaultCapacity}", scratch: true);
            Slang(home, FrameEvents.GroupFn(e.Name), e.Line, FrameEvents.Functions(program, use.Type));
        }

        return grouped;
    }

    /// <summary>The step that gives a module's singletons their first values, before any <c>Start</c>; none when all are zero, as a new world is.</summary>
    private void FirstValues(FrameModule module)
    {
        if (FrameFirstValues.Of(program, module, Name(module)) is not { } first)
            return;
        if (first.Struct is { } text)
        {
            Slang(module, first.Type, first.Line, text);
            Buffer(module, first.Buffer, first.Line, first.Type, "1");
        }

        Once(module, $"_spineFirstValues_{Name(module)}", first.Body, first.Line, new SpineStart(null));
    }

    private static string Name(FrameModule module) => module.Name.Replace('.', '_');

    /// <summary>A row's steps, chained after the last row's: its result words cleared first, then each call and test.</summary>
    private void Row(FlatRow row, SpineStart? start)
    {
        FrameModule module = row.Root.Module;
        int[] results = [.. row.Calls.Where(_results.ContainsKey).Select(c => _results[c])];
        if (results.Length > 0)
        {
            string clears = string.Concat(results.Select(r =>
                $" {Word(r)} = {(row.Calls.First(c => _results.GetValueOrDefault(c, -1) == r).System.Item.Return == "bool" ? "0u" : NoEnum)};"));
            Once(module, $"_spineClear_{row.Root.Name}_{Name(module)}", clears, row.Root.Item.Line, start);
        }

        foreach (FlatStep step in row.Steps)
        {
            if (step is FlatCall call)
                Call(call, start);
            else if (step is FlatTest test)
                Test(test, start);
        }
    }

    /// <summary>A one-thread system of generated code, next in the chain.</summary>
    private void Once(FrameModule module, string name, string body, int line, SpineStart? start, int? test = null, string? path = null)
    {
        Span span = Append(module, body);
        _sites.Add(module, span, line, keepsLines: false);
        Chain(module, new SystemItem(span, line, name, null, After(), new OnceDomain(), [], [], span, []), null, start, line, line, path);
        _lowered[name] = _lowered[name] with { Test = test };
    }

    private IReadOnlyList<string> After() => _row.Count == 0 ? [] : [_row[^1]];

    private void Chain(FrameModule module, SystemItem system, Gate? gate, SpineStart? start, int line, int bodyLine, string? path = null)
    {
        Generate(module, system);
        _lowered[system.Name] = new Lowered(gate is null ? null : Open(gate), Tests(gate), start, module, line, bodyLine, Path: path);
        _row.Add(system.Name);
    }

    /// <summary>The tests a branch is under, outermost first: the last is the one whose step works its calls' args out again.</summary>
    private IReadOnlyList<int> Tests(Gate? gate) => gate is null ? [] : [.. Tests(gate.Outer), _tests[gate.Test]];

    /// <summary>Whether a branch is open: its outer branch, and its own test's word. Numbers only, so a system's own unit can read it.</summary>
    private string Open(Gate gate) =>
        $"{(gate.Outer is null ? "" : $"{Open(gate.Outer)} && ")}({Word(_tests[gate.Test])} == {gate.Open}u)";

    /// <summary>The number of the case a switch's value opens, from 1: the <c>default</c>'s (or 0) when no label matches.</summary>
    private static string Case(IReadOnlyList<SwitchCase> cases)
    {
        uint other = 0u;
        var sb = new System.Text.StringBuilder();
        foreach ((int i, SwitchCase c) in cases.Index())
        {
            if (c.Default)
                other = (uint)i + 1u;
            if (c.Labels.Count > 0)
                sb.Append($"{string.Join(" || ", c.Labels.Select(l => $"_v == uint({l})"))} ? {i + 1}u : ");
        }

        return $"{sb}{other}u";
    }

    /// <summary>
    /// A test: when its outer branch is open, its word is the condition (1 or 0 for an <c>if</c>, the open case's number for a
    /// <c>switch</c>); either way, the args of every batched call it is the innermost test of are worked out again (<c>_spineGateArgs_k</c>).
    /// </summary>
    private void Test(FlatTest test, SpineStart? start)
    {
        int k = _tests[test];
        string condition = FrameConditionText.Of(program, test, call => Word(_results[call]));
        string write = test.Switch ? $"{{ uint _v = uint({condition}); {Word(k)} = {Case(test.Cases)}; }}" : $"{Word(k)} = (({condition}) ? 1u : 0u);";
        string args = _gated.Contains(k) ? $" {GateArgs(k)}();" : "";
        string body = test.Gate is null ? $" {write}{args}" : $" if ({Open(test.Gate)}) {write}{args}";
        Once(test.List.Module, $"_spineTest{k}", body, test.Line, start, _gated.Contains(k) ? k : null, test.Path);
    }

    /// <summary>A call: its system's body over its domain, next in the chain, under its branch.</summary>
    private void Call(FlatCall call, SpineStart? start)
    {
        FrameFunction system = call.System;
        FrameModule module = system.Module;
        string? result = _results.TryGetValue(call, out int r) ? Word(r) : null;
        string name = $"{system.Name}__{_named[system.Name] = _named.GetValueOrDefault(system.Name, -1) + 1}";
        SpawnLoop? loop = SpawnLoop.Of(program, system);
        if (loop is not null)
            TakeIds(call, name, loop, start);
        uint? passed = loop is null ? NumberFromStep(call) : null;
        Span body = Append(module, loop?.Body(program, system, Atomic) ?? FrameCallText.Body(program, call, result, Atomic, passed is not null));
        Domain domain = loop is null ? FrameCallText.Domain(program, system) : loop.Domain(program, system);
        int bodyLine = module.File.Text.AsSpan(0, system.Item.Body.Start).Count('\n') + 1;
        _sites.Add(module, body, bodyLine, keepsLines: true);
        Chain(module, new SystemItem(body, system.Item.Line, name, null, After(), domain, [], [], body, []) { Checked = FrameEvents.Checked(system) }, call.Gate, start, system.Item.Line, bodyLine, call.Path);
        _lowered[name] = _lowered[name] with { FirstRound = passed ?? 0u, Events = FrameEvents.Read(system), Sent = FrameHelpers.Sends(program, system) };
    }

    /// <summary>
    /// The first number a call passes, when its step hands it over (<see cref="SpineDoll1System.FirstRound"/>): the system is
    /// called more than once and gives no command, whose playback and events are told apart by round.
    /// </summary>
    private uint? NumberFromStep(FlatCall call) =>
        call.Arguments.Count > 0 && _calls.GetValueOrDefault(call.System) > 1 && uint.TryParse(call.Arguments[0].TrimEnd('u'), out uint number)
        && FrameHelpers.Of(program, call.System).Append(call.System).All(f => f.Commands.Count == 0) ? number : null;

    /// <summary>The step before a loop of spawns run as threads: it takes every id they give, in the loop's order.</summary>
    private void TakeIds(FlatCall call, string step, SpawnLoop loop, SpineStart? start)
    {
        FrameModule module = call.System.Module;
        if (_scratch.Add(SpawnLoop.Ids))
            Buffer(module, SpawnLoop.Ids, call.System.Item.Line, "uint2", "1", scratch: true);
        Once(module, $"_spineTakeIds_{step}", loop.Taking(program, call.System, call.Gate is null ? null : Open(call.Gate)), call.System.Item.Line, start);
    }

    /// <summary>The helper that updates a singleton's field from many threads, made once, in the singleton's module.</summary>
    private void Atomic(FrameType singleton, FrameType? component, SingletonField field, string op)
    {
        string name = CallBodyRewrite.HelperName(singleton.Name, field.Name, op, component?.Name);
        string at = component is null ? FrameSingletons.Field(program, singleton, field.Name) : FrameSingletons.ComponentField(singleton, component, field.Name);
        if (_atomics.Add(name))
            Slang(program.ModuleOf(singleton), name, field.Line, CallBodyRewrite.Helper(singleton.Name, field, op, at, component?.Name));
    }

    /// <summary>
    /// A look: its body a function of its own over its entity, pixel and columns, and a fragment system that merges what
    /// it returns into the entity's target.
    /// </summary>
    private void Look(FrameModule module, FrameFunction look)
    {
        int bodyLine = module.File.Text.AsSpan(0, look.Item.Body.Start).Count('\n') + 1;
        Slang(module, FrameLooks.Function(look), bodyLine, FrameLooks.Text(program, look));
        Span merge = Append(module, FrameLooks.Merge(program, look));
        _looks.Add(look.Name);
        Generate(module, new SystemItem(merge, look.Item.Line, look.Name, null, [], FrameLooks.Domain(program, look), [], [], merge,
            [new Statement(StatementKind.Merge, merge, look.Item.Line)])
        {
            Opaque = look.Setting("Opaque") is not null,
            OrderDepth = look.Setting("OrderDepth") is not null,
            ReadsBackdrop = look.Shape!.Params.Any(p => p.Role == ParamRole.Backdrop),
        });
    }

    /// <summary>A geometry function: a function of its own but for a meshlet's, and the system that draws with it.</summary>
    private void Geometry(FrameModule module, FrameFunction geometry)
    {
        (string? function, Domain domain, string body) = FrameGeometry.Lower(program, geometry, names);
        int line = geometry.Item.Line, bodyLine = module.File.Text.AsSpan(0, geometry.Item.Body.Start).Count('\n') + 1;
        if (geometry.Shape!.Runs == Runs.Points)
            Slang(module, $"_spineGridPoints_{geometry.Name}", line, FrameGrids.Memory(geometry.Name));
        if (function is not null)
            Slang(module, $"_spineShape_{geometry.Name}", bodyLine, function);
        Span at = Append(module, body);
        _sites.Add(module, at, function is null ? bodyLine : line, keepsLines: function is null);
        _geometry[geometry.Name] = function is null ? bodyLine : line;
        Generate(module, new SystemItem(at, line, geometry.Name, null, [], domain, [], [], at, []));
    }

    /// <summary>The function that works out the args of every batched call under test <paramref name="k"/> (SpineSlangCodegen).</summary>
    public static string GateArgs(int k) => $"_spineGateArgs_{k}";
}
