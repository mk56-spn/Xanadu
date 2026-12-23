using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// The names that can be written at a place of a text: what its reading asks for (<see cref="CaretReading"/>) among what is
/// declared there, by the analysis's own rules of what sees what: a type's members after a dot, a module's public names after its
/// alias, else the locals round the place, the file's own names, those of the modules it opens or names, and the engine's.
/// </summary>
internal sealed class Offers(Entity file, Entity[] words, Visible visible, TypeBodies types, CaretReading reading)
{
    private readonly Expressions _expressions = new(file, words, reading.Steps, types);
    private readonly List<Choice> _choices = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>What the value at the place should be: its type, and the declaration of it when the texts have one.</summary>
    private (string Name, Entity Item)? _wanted;

    private Want _expected = reading.Expected, _also = reading.Also;
    private bool _makes = reading.Makes;

    public Spot? Read()
    {
        if (!reading.Anywhere)
            return null;
        if (_expected == Want.Module)
            return Made(string.Concat(Enumerable.Range(reading.Chain, reading.Before + 1 - reading.Chain).Select(_expressions.Text)));
        if (_expected == Want.Attribute)
            return Made("");
        if (_expected == Want.Word)
        {
            _choices.AddRange(reading.Words.Select(mode => new Choice(new Offered(mode, OfferKind.Case, null, null, "", 0), mode, true, 0)));
            return Made("");
        }

        if (_also.HasFlag(Want.Value))
            FindWanted();
        if (reading.Dot)
            Members();
        else if ((_expected | _also) != Want.None)
            Names();
        return Made("");
    }

    private Spot Made(string path) =>
        new(reading.Start, reading.Typed, _expected, _also, _wanted?.Name, path, reading.Dot, _makes, reading.Asks, _choices);

    /// <summary>What may be called at a name: a function's overloads, or a type as it is made; empty when it isn't known.</summary>
    public IReadOnlyList<(Offered What, Entity File)> Called(int name)
    {
        Entity declared = _expressions.Declared(name);
        if (!declared.IsNull)
            return [.. Overloads.Of(declared).Where(one => one.HasComponent<Declares>()).Select(one => (Offering.Of(one), TypeBodies.FileOf(one)))];
        bool member = reading.Steps.IsDot(name - 1);
        IEnumerable<Offered> engine = !member ? EngineNames.Named(_expressions.Text(name))
            : _expressions.At(name - 2).Type is { } type ? EngineNames.Members(type.Name).Where(offered => offered.Name == _expressions.Text(name)) : [];
        return [.. engine.Select(offered => (offered, file))];
    }

    /// <summary>
    /// Finds the type of the value that goes at the place: the parameter's or the field's in a call, that of what it is given to or
    /// compared with, or the function's result. In a command it also says which kind of name goes there.
    /// </summary>
    private void FindWanted()
    {
        if (reading.Callee >= 0)
        {
            foreach ((Offered what, Entity declaredIn) in Called(reading.Callee))
            {
                if (reading.Naming && what.Kind == OfferKind.Component)
                    OfferArguments(what);
                if (_wanted is null && ParameterAt(what) is { } parameter)
                    Ask(new Typed(parameter.Type, declaredIn));
            }
        }
        else if (reading.Against >= 0 && _expressions.At(reading.Against) is { Many: false, Type: { } against })
            Ask(against);
        else if (_expressions.Declared(reading.Returning) is { IsNull: false } function && TypeBodies.Returned(function) is { } result)
            Ask(result);
    }

    private void Ask(Typed type)
    {
        // Remove takes a component by its name alone.
        _makes = reading.Callee < 0 || _expressions.Text(reading.Callee) != "Remove";
        (_expected, _also) = type.Name switch
        {
            // Leaving the prefab out is fine: the first part may be there instead.
            "Prefab" => (Want.Prefab, Want.Part),
            "Part" => (Want.Part, _makes ? Want.Value : Want.None),
            "Event" => (Want.Event, Want.None),
            "Tag" => (Want.Tag, Want.None),
            _ => (_expected, _also),
        };
        if (_expected == Want.None && type.Name != "void")
            _wanted = (type.Name, types.Item(type));
    }

    /// <summary>The parameter the place is the argument of; the last one again when it takes any number.</summary>
    private Parameter? ParameterAt(Offered what)
    {
        List<Parameter> all = Parameter.Of(what.Takes);
        if (reading.Named is { } name)
            return all.Find(parameter => parameter.Name == name);
        return reading.Argument < all.Count ? all[reading.Argument] : all.Count > 0 && all[^1].Any ? all[^1] : null;
    }

    /// <summary>The names of a call's arguments that aren't given yet.</summary>
    private void OfferArguments(Offered what)
    {
        HashSet<string> given = [];
        for (int k = reading.Callee + 1; k + 1 < words.Length && k <= reading.Before; k++)
        {
            if (_expressions.Text(k + 1) == ":")
                given.Add(_expressions.Text(k));
        }

        List<Parameter> all = Parameter.Of(what.Takes);
        foreach (Parameter parameter in all.Count > 1 ? all.Skip(reading.Argument) : [])
        {
            if (!parameter.Any && parameter.Name.Length > 0 && !given.Contains(parameter.Name) && _seen.Add(parameter.Name + ":"))
                _choices.Add(new Choice(new Offered(parameter.Name, OfferKind.Argument, parameter.Type, null, what.Text, what.At), parameter.Name + ": ", false, 0));
        }
    }

    /// <summary>After a dot: a module's public names, an enum's cases, or what the value before it has.</summary>
    private void Members()
    {
        int last = reading.Before - 1;
        Entity declared = _expressions.Declared(last);
        string alias = _expressions.Text(last);
        // Where a type goes, a module's alias is meant even when something nearer has its name: has<field.Text>(field).
        bool typed = (_expected & (Want.Part | Want.Prefab | Want.Event | Want.Tag | Want.Type)) != 0 && reading.Chain == last && visible.Names.Any(name => name.Alias == alias);
        if (typed || (!declared.IsNull && declared.Tags.Has<Kind.Import>()))
        {
            foreach (SeenName name in visible.Names.Where(name => name.Alias == alias))
                Offer(name.Declared, name.What, name.What.Name, name.Near, always: (_expected | _also) == Want.None);
            return;
        }

        Expressions.Value value = _expressions.At(last);
        if (value.Many || value.Itself is { IsNull: false } rows && rows.Tags.HasAny(Tags.Get<Kind.Inbox, Kind.Outbox, Kind.Pool, Kind.List>()))
        {
            foreach (Offered own in EngineNames.Members(Expressions.PoolOf(value.Itself) ?? "Rows"))
                _choices.Add(new Choice(own, own.Name, false, 0));
            if (value.Many)
                return;
        }

        if (value.Type is not { } type)
            return;
        _wanted = null;
        Entity item = value.Itself is { IsNull: false } itself && !TypeBodies.Body(itself).IsNull ? itself : types.Item(type);
        bool named = !item.IsNull && item == value.Itself && !item.Tags.Has<Kind.Singleton>();
        foreach (Entity member in types.MembersOf(TypeBodies.Body(item)))
        {
            Offered what = Offering.Of(member);
            // A type's own name reaches its cases; a value its fields.
            if (named == (what.Kind == OfferKind.Case) && _seen.Add(what.Name + what.Takes))
                _choices.Add(new Choice(what, what.Name, false, 0));
        }

        if (!item.IsNull)
            return;
        foreach (Offered what in EngineNames.Members(type.Name))
            _choices.Add(new Choice(what, what.Name, false, 0));
        // A vector's are the caller's to list.
        _wanted = (type.Name, default);
    }

    /// <summary>With no dot: every name the place sees that is of a kind it takes.</summary>
    private void Names()
    {
        foreach (Entity local in Locals())
            Offer(local, Offering.Of(local), local.GetComponent<Named>().Value, 0);
        if (_wanted is { Item: { IsNull: false } item } && Is(item, OfferKind.Enum))
            OfferCases(item);
        foreach (SeenName name in visible.Names)
            Offer(name.Declared, name.What, name.Alias is { } alias ? $"{alias}.{name.What.Name}" : name.What.Name, name.Near);
        foreach (Offered what in EngineNames.All)
            Offer(default, what, what.Name, 2);
    }

    /// <summary>An enum's cases, each written after its name.</summary>
    private void OfferCases(Entity item)
    {
        SeenName? seen = visible.Names.FirstOrDefault(name => name.Declared == item);
        string before = seen is null ? "" : seen.Alias is { } alias ? $"{alias}.{seen.What.Name}." : $"{seen.What.Name}.";
        foreach (Entity member in before.Length > 0 ? types.MembersOf(TypeBodies.Body(item)) : [])
        {
            if (member.Tags.Has<Kind.Case>())
                _choices.Add(new Choice(Offering.Of(member), before + member.GetComponent<Named>().Value, true, 0));
        }
    }

    /// <summary>Offers a name when it is of a kind the place takes, or <paramref name="always"/>; the nearest of a name hides the rest.</summary>
    private void Offer(Entity declared, Offered what, string written, int near, bool always = false)
    {
        Want fits = Fits(declared, what);
        bool expected = what.Kind != OfferKind.Alias && (fits & _expected) != 0 || (_also.HasFlag(Want.Value) && fits.HasFlag(Want.Value) && IsWanted(declared, what))
            || (reading.Listing && what.Kind == OfferKind.Function && fits.HasFlag(Want.Statement) && (what.Runs || what is { Takes: "()", Type: "void" }));
        if ((expected || (fits & (_also | _expected)) != 0 || always && fits != Want.None) && _seen.Add(written))
            _choices.Add(new Choice(what, written, expected, near));
    }

    /// <summary>What a name can be used as.</summary>
    private Want Fits(Entity declared, Offered what)
    {
        switch (what.Kind)
        {
            case OfferKind.Component or OfferKind.Relation:
                return Want.Part | Want.Type | Want.Value;
            case OfferKind.Tag:
                return Want.Part | Want.Tag | (declared.Tags.Has<Kind.Placed>() ? Want.Value : 0);
            case OfferKind.Prefab:
                return Want.Prefab;
            case OfferKind.Event:
                return Want.Event;
            case OfferKind.Singleton:
                // One built as a prefab is an entity: its name filters as a prefab's does.
                return Want.Value | (declared.GetComponent<Parsed>().Item is Frames.SingletonItem { Fields.Count: 0 } ? Want.Parameter : 0);
            case OfferKind.Struct or OfferKind.Enum when declared.IsNull:
                return what.Name is "Entity" or "Characters" or "FrameSlice" ? Want.Type : Want.Parameter;
            case OfferKind.Struct or OfferKind.Enum:
                return Want.Type | Want.Value;
            // Whatever is wanted may be behind its dot.
            case OfferKind.Alias:
                return _also | _expected;
            case OfferKind.Function when what.Draws || what.Name is "Frame" or "Start" or "BeforeFrame":
                return Want.None;
            case OfferKind.Function when what.Runs:
                return reading.Listing ? Want.Statement : Want.None;
            default:
                Want value = (what.Type == "void" ? 0 : Want.Value) | (what.Kind == OfferKind.Function ? Want.Statement : 0);
                return _makes && (_expected | _also).HasFlag(Want.Part) && HoldsPart(declared, what) ? value | Want.Part : value;
        }
    }

    /// <summary>Whether a variable holds a component, or a function returns one: either can be given where a component goes.</summary>
    private bool HoldsPart(Entity declared, Offered what) => !declared.IsNull && what.Type is { } type && !type.EndsWith(']')
        && types.Item(new Typed(type.TrimEnd('*'), TypeBodies.FileOf(declared))) is { IsNull: false } item && item.Tags.HasAny(Tags.Get<Kind.Component, Kind.Relation>());

    /// <summary>Whether a name gives the type wanted: a value of it, a function that returns it, or the type itself, which makes one.</summary>
    private bool IsWanted(Entity declared, Offered what)
    {
        if (_wanted is not var (wanted, item))
            return false;
        if (!item.IsNull && declared == item)
            return !Is(item, OfferKind.Enum);
        string type = what.Type?.TrimEnd('*') ?? "";
        return TypeBodies.Unaliased(type) == TypeBodies.Unaliased(wanted)
            && (item.IsNull || declared.IsNull || types.Item(new Typed(type, TypeBodies.FileOf(declared))) == item);
    }

    /// <summary>The locals, parameters and, in a type, fields seen at the place, the innermost scope's first.</summary>
    private IEnumerable<Entity> Locals()
    {
        // One isn't there yet in its own value: Entity e = |.
        int from = reading.Before < 0 ? 0 : words[reading.Steps.Declarator(reading.Before)].GetComponent<Lexeme>().Token.Start;
        Entity scope = default;
        for (int k = reading.Before; k >= 0 && scope.IsNull; k--)
        {
            if (words[k].HasComponent<Inside>())
                scope = words[k].GetComponent<Inside>().Scope;
        }

        for (; !scope.IsNull && scope.HasComponent<Reach>(); scope = scope.Parent)
        {
            if (scope.GetComponent<Reach>() is var reach && (reading.Start <= reach.Start || reading.Start >= reach.End))
                continue;
            foreach (Entity declared in scope.ChildEntities)
            {
                if (declared.HasComponent<Named>() && declared.HasComponent<Declares>() && !declared.Tags.Has<Kind.TypeParameter>()
                    && (scope.Tags.Has<Scope.Struct>() || declared.GetComponent<Declares>().Name.GetComponent<Lexeme>().Token.Start < from))
                    yield return declared;
            }
        }
    }

    private static bool Is(Entity item, OfferKind kind) => item.HasComponent<Declares>() && Offering.Of(item).Kind == kind;
}
