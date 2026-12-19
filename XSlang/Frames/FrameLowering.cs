using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// The frame-list front end (Docs/xslang/frame-lists.md §8): a program read, checked and flattened, then lowered to the
/// <see cref="SpineIr"/> the Spine back end compiles. Engine files still in the old syntax compile beside it.
/// </summary>
public static class FrameCompiler
{
    /// <summary>The <c>pool Buffer</c> a singleton with fields lives in, one row: what the host asks for to read it.</summary>
    public static string SingletonBuffer(string singleton) => FrameSingletons.Buffer(singleton);

    public static CompileResult CompileFrontEnd(IEnumerable<(string Label, string Text)> files, IEnumerable<(string Label, string Text)> oldSyntax)
    {
        FrameProgram program = FrameProgram.Of(files);
        if (program.Problems.Count > 0)
            return CompileResult.Fail(program.Problems);
        try
        {
            return CompileResult.Ok(new FrameLowering(program).Lower(oldSyntax));
        }
        catch (XsError error)
        {
            return CompileResult.Fail([error]);
        }
    }
}

/// <summary>
/// Lowers a flattened program to <see cref="SpineIr"/>:
/// - each call becomes a Doll 1 system of its own, chained in row order, with the numbers its list passes as constants;
/// - each test becomes a one-thread system that writes its gate word, then works out again the args of the batched
///   calls it is the innermost test of;
/// - each call's branch becomes its <see cref="SpineDoll1System.Gate"/>;
/// - each call of a system that returns something has a result word, cleared when its row starts.
/// Gate and result words share one buffer, <see cref="Words"/>. A singleton with fields is a struct in a buffer of one row.
/// </summary>
internal sealed class FrameLowering(FrameProgram program)
{
    /// <summary>The buffer of the frame's gate words, then its result words.</summary>
    public const string Words = "_spineFrameWords";

    /// <summary>What an enum result reads before its call runs: no case's value, so only <c>default</c> is open.</summary>
    private const string NoEnum = "0xFFFFFFFFu";

    private readonly Dictionary<FrameModule, Appendix> _appendices = [];
    private readonly Dictionary<FrameModule, List<Item>> _generated = [];
    private readonly Dictionary<FlatTest, int> _tests = [];
    private readonly Dictionary<FlatCall, int> _results = [];
    private readonly HashSet<int> _gated = [];
    private readonly HashSet<string> _atomics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lowered> _lowered = new(StringComparer.Ordinal);
    private string? _previous;
    private int _systems;

    /// <summary>What a generated system keeps that the IR builder doesn't take from an item.</summary>
    private sealed record Lowered(string? Gate, IReadOnlyList<int> GateTests, bool Start, FrameModule Module, int Line, int BodyLine, int? Test = null)
    {
        public IReadOnlyList<string> Events { get; init; } = [];
    }

    /// <summary>Generated text after a module's own: item spans point into the whole.</summary>
    private sealed class Appendix(string original)
    {
        private readonly System.Text.StringBuilder _text = new(original + "\n");

        public string Text => _text.ToString();

        public Span Add(string text)
        {
            int start = _text.Length;
            _text.Append(text).Append('\n');
            return new Span(start, start + text.Length);
        }
    }

    private static string Word(int index) => $"{Words}.slot(0u)[{index}u]";

    public SpineIr Lower(IEnumerable<(string Label, string Text)> oldSyntax)
    {
        List<FlatRow> rows = [.. program.StartRows];
        if (program.FrameRow is { } frame)
            rows.Add(frame);
        Number(rows);
        foreach (FrameModule module in program.Modules)
            Singletons(module);
        if (_tests.Count + _results.Count > 0)
        {
            FrameModule home = program.Frame?.Module ?? program.Modules[0];
            Buffer(home, Words, 0, "uint", $"{_tests.Count + _results.Count}");
        }

        HashSet<string> grouped = Events(rows);
        foreach (FrameModule module in program.Modules)
            FirstValues(module);
        foreach (FlatRow row in rows)
            Row(row, start: row != program.FrameRow);

        List<XsFile> files = [.. oldSyntax.Select(file => Parser.ParseFile(file.Label, file.Text))];
        foreach (FrameModule module in program.Modules)
            files.Add(File(module));
        SpineIr ir = SpineIrBuilder.Build(new XsProgram(files));
        return ir with
        {
            Events = [.. ir.Events.Select(e => grouped.Contains(e.Name) ? e with { Group = FrameEvents.GroupFn(e.Name) } : e)],
            Doll1Systems = [.. ir.Doll1Systems.Select(s => _lowered.TryGetValue(s.Name, out Lowered? l)
                ? s with { Line = l.Line, BodyLine = l.BodyLine, SourceLabel = l.Module.File.Label, Gate = l.Gate, GateTests = l.GateTests, Start = l.Start, Test = l.Test, EventsRead = l.Events }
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
                        throw FrameCallText.NotYet(helper, helper.Commands[0].Line, $"cmd.{helper.Commands[0].Verb} in a helper (give it in the system)", 4);
                    items.Add(new SlangItem(function.At, function.Line, function.Name) { Exported = function.Exported });
                    break;
                // A prefab is a tag on what it makes, and so is a singleton built as one.
                case PrefabItem or SingletonItem { Fields.Count: 0 }:
                    items.Add(new TagItem(item.At, item.Line, FrameTypes.Name(item, "")!, item.Exported) { Exported = item.Exported });
                    break;
                case FunctionItem or SingletonItem:
                    break;
                default:
                    items.Add(item);
                    break;
            }
        }

        items.AddRange(_generated.GetValueOrDefault(module) ?? []);
        string text = _appendices.TryGetValue(module, out Appendix? appendix) ? appendix.Text : module.File.Text;
        return new XsFile(module.File.Label, text, Lexer.Read(text, module.File.Label, []), items);
    }

    private Span Append(FrameModule module, string text)
    {
        if (!_appendices.TryGetValue(module, out Appendix? appendix))
            _appendices[module] = appendix = new Appendix(module.File.Text);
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
            if (singleton.Fields.Count > 0)
            {
                string fields = string.Concat(singleton.Fields.Select(f => $" {f.Type} {f.Name}{(f.Size is null ? "" : $"[{f.Size}]")};"));
                Slang(module, name, singleton.Line, $"struct {name} {{{fields} }};");
                string sets = string.Concat(singleton.Fields.Where(f => f.Initial is not null).Select(f =>
                    $" {{ {f.Type} _v{(f.Size is null ? "" : $"[{f.Size}]")} = {f.Initial}; _s.{f.Name} = _v; }}"));
                Slang(module, FrameSingletons.First(name), singleton.Line, $"{name} {FrameSingletons.First(name)}() {{ {name} _s = ({name})0;{sets} return _s; }}");
            }

            Buffer(module, FrameSingletons.Buffer(name), singleton.Line, singleton.Fields.Count > 0 ? name : "Entity", "1");
        }
    }

    private void Slang(FrameModule module, string name, int line, string text) => Generate(module, new SlangItem(Append(module, text), line, name));

    private void Buffer(FrameModule module, string name, int line, string type, string rows) =>
        Generate(module, new PoolItem(Append(module, $"// {name}"), line, PoolKind.Buffer, name, "1", new Dictionary<string, string> { ["type"] = type, ["rows"] = rows }));

    /// <summary>What an entity's events need: for each event some call reads so, its rows by entity and the functions over them.</summary>
    private HashSet<string> Events(IEnumerable<FlatRow> rows)
    {
        HashSet<string> grouped = new(StringComparer.Ordinal);
        foreach (ParamUse use in rows.SelectMany(r => r.Calls).SelectMany(c => c.System.Shape!.Params).Where(p => p.Role == ParamRole.Events))
        {
            if (!grouped.Add(use.Type!.Name))
                continue;
            FrameModule home = program.Modules.First(m => m.Name == use.Type.Module);
            var e = (EventItem)use.Type.Item!;
            Buffer(home, FrameEvents.Buffer(e.Name), e.Line, "uint2", e.Capacity ?? $"{SpineEvent.DefaultCapacity}");
            Slang(home, FrameEvents.GroupFn(e.Name), e.Line, FrameEvents.Functions(program, use.Type));
        }

        return grouped;
    }

    /// <summary>
    /// A step that gives a module's singletons their first values and makes those that are entities, before any
    /// <c>Start</c>; none when they are all zero, as a new world is.
    /// </summary>
    private void FirstValues(FrameModule module)
    {
        SingletonItem[] valued = [.. module.File.Items.OfType<SingletonItem>().Where(s => s.Fields.Count == 0 || s.Fields.Any(f => f.Initial is not null))];
        if (valued.Length > 0)
            Once(module, $"_spineFirstValues_{Word(module)}", string.Concat(valued.Select(s => s.Fields.Count == 0
                ? FrameSingletons.Make(program, program.Type(module, s.Name)!) : $" {FrameSingletons.Row(s.Name)} = {FrameSingletons.First(s.Name)}();")), valued[0].Line, start: true);
    }

    private static string Word(FrameModule module) => module.Name.Replace('.', '_');

    /// <summary>A row's steps, chained after the last row's: its result words cleared first, then each call and test.</summary>
    private void Row(FlatRow row, bool start)
    {
        FrameModule module = row.Root.Module;
        int[] results = [.. row.Calls.Where(_results.ContainsKey).Select(c => _results[c])];
        if (results.Length > 0)
        {
            string clears = string.Concat(results.Select(r =>
                $" {Word(r)} = {(row.Calls.First(c => _results.GetValueOrDefault(c, -1) == r).System.Item.Return == "bool" ? "0u" : NoEnum)};"));
            Once(module, $"_spineClear_{row.Root.Name}_{Word(module)}", clears, row.Root.Item.Line, start);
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
    private void Once(FrameModule module, string name, string body, int line, bool start, int? test = null)
    {
        Span span = Append(module, body);
        Chain(module, new SystemItem(span, line, name, null, After(), new OnceDomain(), [], [], span, []), null, start, line, line);
        _lowered[name] = _lowered[name] with { Test = test };
    }

    private IReadOnlyList<string> After() => _previous is null ? [] : [_previous];

    private void Chain(FrameModule module, SystemItem system, Gate? gate, bool start, int line, int bodyLine)
    {
        Generate(module, system);
        _lowered[system.Name] = new Lowered(gate is null ? null : Open(gate), Tests(gate), start, module, line, bodyLine);
        _previous = system.Name;
    }

    /// <summary>The tests a branch is under, outermost first: the last is the one whose step works its calls' args out again.</summary>
    private IReadOnlyList<int> Tests(Gate? gate) => gate is null ? [] : [.. Tests(gate.Outer), _tests[gate.Test]];

    /// <summary>Whether a branch is open: its outer branch, and its own test's word against its labels.</summary>
    private string Open(Gate gate)
    {
        string word = Word(_tests[gate.Test]);
        string own;
        if (!gate.Test.Switch)
            own = $"{word} == {(gate.Labels.Single() == "true" ? "1u" : "0u")}";
        else
        {
            List<string> parts = [.. gate.Labels.Select(l => $"{word} == uint({l})")];
            if (gate.Default)
                parts.Add((gate.Others ?? []).Count == 0 ? "true" : $"({string.Join(" && ", gate.Others!.Select(o => $"{word} != uint({o})"))})");
            own = string.Join(" || ", parts);
        }

        return gate.Outer is null ? $"({own})" : $"{Open(gate.Outer)} && ({own})";
    }

    /// <summary>
    /// A test: when its outer branch is open, its word is the condition (1 or 0 for an <c>if</c>, the value for a
    /// <c>switch</c>); either way, the args of every batched call it is the innermost test of are worked out again (<c>_spineGateArgs_k</c>).
    /// </summary>
    private void Test(FlatTest test, bool start)
    {
        int k = _tests[test];
        string condition = Condition(test);
        string value = test.Switch ? $"uint({condition})" : $"(({condition}) ? 1u : 0u)";
        string write = $"{Word(k)} = {value};";
        string args = _gated.Contains(k) ? $" {GateArgs(k)}();" : "";
        string body = test.Gate is null ? $" {write}{args}" : $" if ({Open(test.Gate)}) {write}{args}";
        Once(test.List.Module, $"_spineTest{k}", body, test.Line, start, _gated.Contains(k) ? k : null);
    }

    /// <summary>A call: its system's body over its domain, next in the chain, under its branch.</summary>
    private void Call(FlatCall call, bool start)
    {
        FrameFunction system = call.System;
        FrameModule module = system.Module;
        string? result = _results.TryGetValue(call, out int r) ? Word(r) : null;
        Span body = Append(module, FrameCallText.Body(program, call, result, Atomic));
        string name = $"{system.Name}__{_systems++}";
        Domain domain = FrameCallText.Domain(program, system);
        int bodyLine = module.File.Text.AsSpan(0, system.Item.Body.Start).Count('\n') + 1;
        Chain(module, new SystemItem(body, system.Item.Line, name, null, After(), domain, [], [], body, []), call.Gate, start, system.Item.Line, bodyLine);
        _lowered[name] = _lowered[name] with { Events = FrameEvents.Read(system) };
    }

    /// <summary>The helper that updates a singleton's field from many threads, made once, in the singleton's module.</summary>
    private void Atomic(ParamUse use, SingletonField field, string op)
    {
        if (!_atomics.Add(CallBodyRewrite.HelperName(use.Type!.Name, field.Name, op)))
            return;
        FrameModule home = program.Modules.First(m => m.Name == use.Type.Module);
        Slang(home, CallBodyRewrite.HelperName(use.Type.Name, field.Name, op), field.Line,
            CallBodyRewrite.Helper(use.Type.Name, field, op, FrameSingletons.Field(program, use.Type, field.Name)));
    }

    /// <summary>
    /// A test's condition as Slang: the system it calls read from that call's result word, each loop counter as its
    /// value this round and each singleton its list takes as its buffer's row.
    /// </summary>
    private string Condition(FlatTest test)
    {
        string text = test.Condition.Text;
        List<Token> tokens = Lexer.Read(text, test.List.Module.File.Label, []);
        Dictionary<string, FrameType> singletons = (test.List.Shape?.Params ?? [])
            .Where(p => p.Role == ParamRole.Singleton && p.Param.Name is not null)
            .ToDictionary(p => p.Param.Name!, p => p.Type!, StringComparer.Ordinal);
        foreach (Param p in test.List.Item.Params ?? [])
            if (p.Name is not null && program.Type(test.List.Module, p.Type) is { Kind: TypeKind.Singleton } type)
                singletons[p.Name] = type;
        var sb = new System.Text.StringBuilder();
        int at = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            bool member = k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->"));
            string? with = null;
            int end = k;
            if (!token.IsWord || member)
                continue;
            if (token.Text == "Count" && k + 1 < tokens.Count && tokens[k + 1].Is("<"))
                throw new XsError(test.List.Module.File.Label, test.Line, "Count<T>() in a condition isn't built yet (frame-lists.md §9 step 5)");
            if (test.Result is { } call && Called(tokens, k, call) is { } close)
            {
                string word = Word(_results[call]);
                (with, end) = (call.System.Item.Return == "bool" ? $"({word} != 0u)" : word, close);
            }
            else if (test.Counters.TryGetValue(token.Text, out uint value))
                with = $"{value}u";
            else if (singletons.TryGetValue(token.Text, out FrameType? single))
                (with, end) = FrameSingletons.Access(program, single, tokens, k, test.List.Module.File.Label);
            if (with is null)
                continue;
            sb.Append(text, at, token.Start - at).Append(with);
            at = tokens[end].End;
            k = end;
        }

        return sb.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>The closing parenthesis of the call of <paramref name="call"/>'s system that starts at token <paramref name="k"/> (<c>Name(…)</c> or <c>alias.Name(…)</c>); null when none does.</summary>
    private static int? Called(List<Token> tokens, int k, FlatCall call)
    {
        int name = k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].Text == call.System.Name ? k + 2 : k;
        if (tokens[name].Text != call.System.Name || name + 1 >= tokens.Count || !tokens[name + 1].Is("("))
            return null;
        int depth = 0;
        for (int j = name + 1; j < tokens.Count; j++)
        {
            depth += tokens[j].Is("(") ? 1 : tokens[j].Is(")") ? -1 : 0;
            if (depth == 0)
                return j;
        }

        return null;
    }

    /// <summary>The function that works out the args of every batched call under test <paramref name="k"/> (SpineSlangCodegen).</summary>
    public static string GateArgs(int k) => $"_spineGateArgs_{k}";
}
