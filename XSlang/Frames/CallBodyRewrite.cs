namespace XSlang.Frames;

/// <summary>
/// A system's, look's or helper's body as generated code (Docs/xslang/frame-lists.md §8): each singleton it names read as its buffer's
/// row; from many threads, each update of a singleton's field (§5.4) an atomic through a helper of its own
/// (<see cref="Helper"/>); each command its recording statements (<see cref="FrameCommands"/>); each field read through a
/// prefab its component's column; each <c>return value;</c> written into the call's result word (a look's stays, having none). Lines stay where they were.
/// </summary>
internal sealed class CallBodyRewrite(FrameProgram program, FrameFunction system, string? resultWord, Action<FrameType, FrameType?, SingletonField, string> atomic)
{
    private readonly IReadOnlyList<Token> _tokens = system.Module.File.Tokens;
    private readonly string _text = system.Module.File.Text;
    private readonly Dictionary<int, SingletonUse> _singletons = system.Singletons.ToDictionary(u => u.From);
    private readonly Dictionary<string, ParamUse> _prefabs = Named(system, ParamRole.MadeFrom);
    private readonly Dictionary<string, ParamUse> _events = Named(system, ParamRole.Events);
    /// <summary>The components a look or a corner function is given as pointers.</summary>
    private readonly HashSet<string> _pointers = [.. TakesPointers(system) ? FrameLooks.InPlace(program, system) : []];
    private readonly HashSet<int> _pointerArgs = TakesPointers(system) ? ReadOnlyWrites.PointerArgs(program, system) : [];
    private readonly Dictionary<int, FrameCommand> _commands = system.Commands.ToDictionary(c => c.At);
    private readonly Dictionary<int, (FrameCommand Command, int EqualsAt)> _spawnAssigns = SpawnAssigns(system);

    private static Dictionary<int, (FrameCommand, int)> SpawnAssigns(FrameFunction system)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        int body = system.Item.BodyTokens.Start.Value;
        Dictionary<int, (FrameCommand, int)> map = [];
        foreach (FrameCommand cmd in system.Commands)
        {
            if (cmd.Verb is not ("Spawn" or "SpawnChild") || !tokens[cmd.At - 1].Is("="))
                continue;
            int start = FrameCommands.AssignStart(tokens, body, cmd.At - 1);
            if (start >= 0 && !(tokens[start].Is("Entity") && start + 2 == cmd.At - 1))
                map[start] = (cmd, cmd.At - 1);
        }
        return map;
    }

    private static bool TakesPointers(FrameFunction system) => system.Role == FunctionRole.Look || system.Shape?.Runs == Runs.Corners;

    private static Dictionary<string, ParamUse> Named(FrameFunction system, ParamRole role) => (system.Shape?.Params ?? [])
        .Where(p => p.Role == role && p.Param.Name is not null).ToDictionary(p => p.Param.Name!, StringComparer.Ordinal);

    /// <summary>The name of the helper that updates <paramref name="field"/> of <paramref name="singleton"/> by <paramref name="op"/> (Add, Max, Min, And, Or, Xor).</summary>
    public static string HelperName(string singleton, string field, string op, string? component = null) =>
        component is null ? $"_spineAtomic{op}_{singleton}_{field}" : $"_spineAtomic{op}_{singleton}_{component}_{field}";

    /// <summary>
    /// The helper that updates a field atomically and returns what it held before; an array field takes its index first.
    /// </summary>
    /// <param name="at">The field as generated code reaches it (<see cref="FrameSingletons.Field"/>).</param>
    public static string Helper(string singleton, SingletonField field, string op, string at, string? component = null)
    {
        string index = field.Size is null ? "" : "[k]";
        string takes = field.Size is null ? "" : "uint k, ";
        return $"{field.Type} {HelperName(singleton, field.Name, op, component)}({takes}{field.Type} v) {{ {field.Type} o; Interlocked{op}({at}{index}, v, o); return o; }}";
    }

    /// <summary>Tokens <paramref name="from"/> up to <paramref name="to"/>, the text <paramref name="start"/> to <paramref name="end"/> they lie in, rewritten.</summary>
    public string Text(int from, int to, int start, int end)
    {
        List<(int Start, int End, string Text)> edits = [];
        for (int k = from; k < to; k++)
        {
            Token token = _tokens[k];
            bool member = k > 0 && (_tokens[k - 1].Is(".") || _tokens[k - 1].Is("->"));
            if (_spawnAssigns.TryGetValue(k, out (FrameCommand Command, int EqualsAt) assign) && assign.Command.Close < to)
            {
                string lhs = Text(k, assign.EqualsAt, _tokens[k].Start, _tokens[assign.EqualsAt - 1].End);
                string recorded = FrameCommands.Lower(program, system, assign.Command, (f, t) => Text(f, t, _tokens[f].Start, _tokens[t - 1].End), lhs);
                edits.Add(Padded(k, assign.Command.Close + 1, recorded));
                k = assign.Command.Close + 1;
            }
            else if (token.Is("return") && resultWord is null && _commands.TryGetValue(k + 1, out FrameCommand? retCmd) && retCmd.Verb is "Spawn" or "SpawnChild")
            {
                string recorded = FrameCommands.Lower(program, system, retCmd, (f, t) => Text(f, t, _tokens[f].Start, _tokens[t - 1].End));
                edits.Add(Padded(k, retCmd.Close + 1, recorded));
                k = retCmd.Close + 1;
            }
            else if (token.Is("return") && resultWord is not null && !_tokens[k + 1].Is(";"))
            {
                int semicolon = Close(k + 1, to);
                string value = Text(k + 1, semicolon, _tokens[k + 1].Start, _tokens[semicolon].Start);
                string write = system.Item.Return == "bool"
                    ? $"{{ if ({value}) {resultWord} = 1u; return; }}"
                    : $"{{ {resultWord} = uint({value}); return; }}";
                edits.Add(Padded(k, semicolon, write));
                k = semicolon;
            }
            else if (_commands.TryGetValue(k, out FrameCommand? command))
            {
                string recorded = FrameCommands.Lower(program, system, command, (f, t) => Text(f, t, _tokens[f].Start, _tokens[t - 1].End));
                edits.Add(Padded(k, command.Close + 1, recorded));
                k = command.Close + 1;
            }
            else if (!member && FrameConditionText.IsCount(_tokens, k))
            {
                (string count, int last) = FrameConditionText.Counted(program, system.Module, _tokens, k, system.Item.Line);
                edits.Add(Padded(k, last, count));
                k = last;
            }
            else if (token.IsWord && !member && _prefabs.TryGetValue(token.Text, out ParamUse? prefab))
                edits.Add((token.Start, token.End, FramePrefabs.Column(program, system, prefab, k)));
            else if (token.IsWord && !member && _pointers.Contains(token.Text) && !_tokens[k + 1].Is(".") && !_pointerArgs.Contains(k))
                edits.Add((token.Start, token.End, $"(*{token.Text})"));
            else if (token.IsWord && !member && _events.TryGetValue(token.Text, out ParamUse? events))
            {
                // An index is made a uint for the array's subscript; `.count` is its own field.
                if (_tokens[k + 1].Is("["))
                {
                    int last = Close(k + 1, to, "]");
                    edits.Add(Padded(k, last, $"{token.Text}[uint({Text(k + 2, last, _tokens[k + 2].Start, _tokens[last].Start)})]"));
                    k = last;
                }
                else
                    k += 2;
            }
            else if (_singletons.TryGetValue(k, out SingletonUse? use))
            {
                if (use.First)
                {
                    edits.Add(Padded(k, use.At + 2, $"{FrameSingletons.First(use.Type.Name)}()"));
                    k = use.At + 2;
                }
                else if (system.Many && Update(to, use) is { } update)
                {
                    edits.Add(Padded(update.First, update.Last, update.Text));
                    k = update.Last;
                }
                else
                {
                    (string access, int last) = FrameSingletons.Access(program, use.Type, _tokens, use.At, system.Module.File.Label);
                    edits.Add((token.Start, _tokens[last].End, access));
                    k = last;
                }
            }
        }

        var sb = new System.Text.StringBuilder();
        int at = start;
        foreach ((int s, int e, string with) in edits)
        {
            sb.Append(_text, at, s - at).Append(with);
            at = e;
        }

        return sb.Append(_text, at, end - at).ToString();
    }

    /// <summary>The edit over tokens <paramref name="first"/> to <paramref name="last"/>, the newlines it covers after it so the lines below stay put.</summary>
    private (int, int, string) Padded(int first, int last, string with)
    {
        (int start, int end) = (_tokens[first].Start, _tokens[last].End);
        return (start, end, with + new string('\n', _text.AsSpan(start, end - start).Count('\n')));
    }

    /// <summary>
    /// An update of a singleton's field from many threads, as its helper's call:
    /// <c>s.f++</c> is what it held, <c>++s.f</c> what it holds after, <c>s.f += v</c>, <c>s.f -= v</c>, <c>s.f &amp;= v</c>,
    /// <c>s.f |= v</c>, <c>s.f ^= v</c> and <c>s.f = max(s.f, v)</c> (or min) what it held. Null when the field is only read or assigned there.
    /// </summary>
    private (int First, int Last, string Text)? Update(int to, SingletonUse use)
    {
        (int from, int k) = (use.From, use.At);
        if (k + 2 >= to || !_tokens[k + 1].Is("."))
            return null;
        string member = _tokens[k + 2].Text;
        FrameType? component = null;
        SingletonField? field;
        int after;
        if (FrameSingletons.IsEntity(use.Type) && FrameSingletons.Part(program, use.Type, member) is { } part)
        {
            if (k + 4 >= to || !_tokens[k + 3].Is("."))
                return null;
            component = part;
            field = FrameFields.Of(program, part).FirstOrDefault(f => f.Name == _tokens[k + 4].Text);
            after = k + 5;
        }
        else
        {
            field = FrameSingletons.Fields(program, use.Type).FirstOrDefault(f => f.Name == member);
            after = k + 3;
        }
        if (field is null)
            return null;
        string type = field.Type;
        string index = "";
        if (field.Size is not null && after < to && _tokens[after].Is("["))
        {
            int close = Close(after, to, "]");
            index = $"uint({Text(after + 1, close, _tokens[after + 1].Start, _tokens[close].Start)}), ";
            after = close + 1;
        }

        string Call(string op, string value)
        {
            atomic(use.Type, component, field, op);
            return $"{HelperName(use.Type.Name, field.Name, op, component?.Name)}({index}{value})";
        }

        string Minus(string value) => $"{type}(0) - {type}({value})";
        if (_tokens[from - 1].Is("++") || _tokens[from - 1].Is("--"))
        {
            bool up = _tokens[from - 1].Is("++");
            return (from - 1, after - 1, up ? $"({Call("Add", $"{type}(1)")} + {type}(1))" : $"({Call("Add", Minus("1"))} - {type}(1))");
        }

        if (after >= to)
            return null;
        Token op = _tokens[after];
        if (op.Is("++") || op.Is("--"))
            return (from, after, Call("Add", op.Is("++") ? $"{type}(1)" : Minus("1")));
        if (op.Is("+=") || op.Is("-=") || op.Is("&=") || op.Is("|=") || op.Is("^="))
        {
            int end = Close(after + 1, to, null);
            string value = Text(after + 1, end, _tokens[after + 1].Start, _tokens[end].Start);
            string atom = op.Text switch { "+=" or "-=" => "Add", "&=" => "And", "|=" => "Or", _ => "Xor" };
            return (from, end - 1, Call(atom, op.Is("-=") ? Minus(value) : $"{type}({value})"));
        }

        if (SingletonWrites.IsMinMax(_tokens, from, after, to))
        {
            int close = Close(after + 2, to, ")");
            int comma = Comma(after + 3, close);
            string value = Text(comma + 1, close, _tokens[comma + 1].Start, _tokens[close].Start);
            return (from, close, Call(_tokens[after + 1].Is("max") ? "Max" : "Min", $"{type}({value})"));
        }

        return null;
    }

    /// <summary>
    /// The token that closes what opens at <paramref name="open"/> (<paramref name="closer"/>); with none, the first
    /// <c>;</c>, <c>,</c> or closing bracket at its own depth from <paramref name="open"/> on; <c>;</c> by default.
    /// </summary>
    private int Close(int open, int to, string? closer = ";")
    {
        int depth = 0;
        for (int k = open; k < to; k++)
        {
            bool opens = _tokens[k].Is("(") || _tokens[k].Is("[") || _tokens[k].Is("{");
            bool closes = _tokens[k].Is(")") || _tokens[k].Is("]") || _tokens[k].Is("}");
            if (closer is null && depth == 0 && (closes || _tokens[k].Is(";") || _tokens[k].Is(",")))
                return k;
            depth += opens ? 1 : closes ? -1 : 0;
            if (closer == ";" && depth == 0 && _tokens[k].Is(";"))
                return k;
            if (closer is ")" or "]" && depth == 0 && closes)
                return k;
        }

        return to;
    }

    /// <summary>The comma at depth 0 between <paramref name="from"/> and <paramref name="to"/>.</summary>
    private int Comma(int from, int to)
    {
        int depth = 0;
        for (int k = from; k < to; k++)
        {
            depth += _tokens[k].Is("(") || _tokens[k].Is("[") ? 1 : _tokens[k].Is(")") || _tokens[k].Is("]") ? -1 : 0;
            if (depth == 0 && _tokens[k].Is(","))
                return k;
        }

        return to;
    }
}
