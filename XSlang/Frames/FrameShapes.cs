namespace XSlang.Frames;

/// <summary>What a system runs over (§5.1).</summary>
public enum Runs
{
    /// <summary>One thread: it takes nothing, or only numbers its list passes.</summary>
    Once,

    /// <summary>A thread per entity that matches its components, tags and prefabs.</summary>
    Entities,

    /// <summary><c>[Threads(n)]</c>: a thread per number below n.</summary>
    Threads,

    /// <summary><c>[Groups(n, k)]</c>: n workgroups of k threads.</summary>
    Groups,

    /// <summary>A thread per event of one type this frame, or per structural change of one kind.</summary>
    Events,

    /// <summary>A thread per row of one relation the world holds.</summary>
    Relations,

    /// <summary>A look: a thread per pixel of each entity it draws.</summary>
    Pixels,

    /// <summary>Geometry, <c>[Meshlet(corners, triangles, meshlets)]</c>: a workgroup per meshlet of each entity.</summary>
    Meshlets,

    /// <summary>Geometry, <c>[Corners(n)]</c>: a thread per corner of each primitive of each entity's <c>DynamicMesh</c>.</summary>
    Corners,

    /// <summary>Geometry, <c>[Grid(across, down)]</c>: a call per point of the grid each entity is drawn as.</summary>
    Points,
}

/// <summary>What one parameter of a system or a look is.</summary>
public enum ParamRole
{
    Entity,
    Read,
    Write,
    With,
    Without,

    /// <summary>A named prefab: the entity was made from it (or from one built on it); its fields are read through the name.</summary>
    MadeFrom,
    Event,

    /// <summary><c>T[] name</c>: the entity's events of type T this frame.</summary>
    Events,
    Relation,

    /// <summary>The <c>Entity</c> that carries a relation's row.</summary>
    Owner,
    Pixel,
    Backdrop,
    Meshlet,
    Corner,
    Point,

    /// <summary>The primitive a corner is of: a row of the entity's <c>DynamicMesh</c>.</summary>
    Row,
    Thread,
    Group,

    /// <summary>A number the calling list passes: a loop counter or a literal.</summary>
    Passed,
}

/// <summary>One parameter and what it is, with the type it names.</summary>
public sealed record ParamUse(Param Param, ParamRole Role, FrameType? Type);

/// <summary>A system's, a look's or a geometry function's shape: what it runs over, each parameter, and its settings in square brackets.</summary>
/// <param name="Count">The thread count of <c>[Threads(n)]</c>, or the group count of <c>[Groups(n, k)]</c>.</param>
/// <param name="GroupSize">The k of <c>[Groups(n, k)]</c>.</param>
/// <param name="Where">The filter of <c>[Where(…)]</c>, over an indexed component.</param>
/// <param name="Returns">What it returns: <c>void</c>, <c>bool</c>, an enum, or a look's colour.</param>
public sealed record SystemShape(Runs Runs, IReadOnlyList<ParamUse> Params, string? Count, string? GroupSize, string? Where, string Returns)
{
    /// <summary>The parameters the calling list fills, in order.</summary>
    public IEnumerable<ParamUse> Passed => Params.Where(p => p.Role == ParamRole.Passed);
}

/// <summary>Reads a system's parameters and settings into its <see cref="SystemShape"/>, with a problem for each that doesn't fit.</summary>
internal static class FrameShapes
{
    private static readonly string[] SystemSettings = ["Threads", "Groups", "Where", "LastFrame"];
    private static readonly string[] GeometrySettings = ["Meshlet", "Corners", "Grid"];
    private static readonly string[] LookSettings = ["Blend", "Opaque", "OrderDepth"];

    /// <summary>Whether every parameter is one the compiler fills and it returns what a system may: what makes an unused one an error.</summary>
    public static bool IsSystemShaped(FrameProgram program, FrameFunction function)
    {
        FunctionItem item = function.Item;
        if (item.Params is not { } parameters || !Returnable(program, function))
            return false;
        bool counted = item.AttributeList.Any(a => a.Name is "Threads" or "Groups");
        return parameters.All(p => program.Type(function.Module, p.Type) is { } type
            && (type.Kind is not (TypeKind.Scalar or TypeKind.Enum or TypeKind.Struct or TypeKind.Unknown) || counted && type.Kind == TypeKind.Scalar));
    }

    private static bool Returnable(FrameProgram program, FrameFunction function) =>
        function.Item.Return is "void" or "bool" || program.Type(function.Module, function.Item.Return)?.Kind == TypeKind.Enum;

    public static SystemShape Of(FrameProgram program, FrameFunction function)
    {
        FunctionItem item = function.Item;
        FrameModule module = function.Module;
        void Problem(int line, string message) => program.Problem(module, line, $"{function.Name}: {message}");

        XsAttribute? threads = item.AttributeList.FirstOrDefault(a => a.Name == "Threads");
        XsAttribute? groups = item.AttributeList.FirstOrDefault(a => a.Name == "Groups");
        XsAttribute? where = item.AttributeList.FirstOrDefault(a => a.Name == "Where");
        if (threads is not null && groups is not null)
            Problem(item.Line, "[Threads] and [Groups] both say how many threads run: write one");
        string? count = threads?.Value ?? groups?.Value;
        string? groupSize = null;
        if (groups?.Value is { } written)
        {
            if (Settings(written) is [var many, var size])
                (count, groupSize) = (many, size);
            else
                Problem(item.Line, "[Groups(n, k)] takes how many groups and the threads in each");
        }

        List<ParamUse> uses = [];
        bool corners = item.AttributeList.Any(a => a.Name == "Corners");
        int counters = threads is not null ? 1 : groups is not null ? 2 : 0;
        foreach (Param p in item.Params ?? [])
        {
            FrameType? type = program.Type(module, p.Type);
            ParamRole? role = Role(p, type, corners, ref counters, out string? why);
            if (role is null)
                Problem(p.Line, why!);
            else
                uses.Add(new ParamUse(p, role.Value, type));
        }

        if (counters > 0)
            Problem(item.Line, threads is not null ? "[Threads(n)] gives its first parameter the thread's number: 'uint i'"
                : "[Groups(n, k)] gives its first two parameters the group and the thread: 'uint group, uint thread'");
        Runs runs = Domain(uses, threads is not null, groups is not null, out string? clash);
        if (clash is not null)
            Problem(item.Line, clash);
        foreach (ParamUse use in uses)
            if (use.Param.Changed && FrameChanges.Problem(use, runs, item.Return) is { } unwatched)
                Problem(use.Param.Line, unwatched);
        Check(program, function, runs, uses, where, Problem);
        return new SystemShape(runs, uses, count, groupSize, where?.Value, item.Return);
    }

    /// <summary>What a setting's parentheses hold, split at the commas outside any of its own.</summary>
    internal static IReadOnlyList<string> Settings(string text)
    {
        List<string> parts = [];
        int depth = 0, from = 0;
        for (int i = 0; i < text.Length; i++)
        {
            depth += text[i] is '(' or '[' ? 1 : text[i] is ')' or ']' ? -1 : 0;
            if (depth != 0 || text[i] != ',')
                continue;
            parts.Add(text[from..i].Trim());
            from = i + 1;
        }

        return [.. parts, text[from..].Trim()];
    }

    /// <summary>What one parameter is, or null with <paramref name="why"/>.</summary>
    private static ParamRole? Role(Param p, FrameType? type, bool corners, ref int counters, out string? why)
    {
        why = null;
        if (type is null)
        {
            why = $"no component, tag, event, relation or prefab is called {p.Type}";
            return null;
        }

        bool bare = p.Name is null;
        if (type.Kind == TypeKind.Singleton && !(bare && FrameSingletons.IsEntity(type)))
        {
            why = FrameSingletons.NoParameter(p.Type);
            return null;
        }

        // A singleton built as a prefab is an entity, so its bare name filters as a prefab's does.
        bool filters = type.Kind is TypeKind.Component or TypeKind.Tag or TypeKind.Prefab || FrameSingletons.IsEntity(type);
        if (p.Not && (!bare || !filters))
        {
            why = $"'!{p.Type}' filters out entities with it: write it bare, on a component, tag or prefab";
            return null;
        }

        if (p.Array && type.Kind != TypeKind.Event)
        {
            why = $"'{p.Type}[]' takes an entity's events: {p.Type} is not an event";
            return null;
        }

        if (bare && !filters)
        {
            why = $"'{p.Type}' needs a name: only components, tags and prefabs are written bare, as filters";
            return null;
        }

        switch (type.Kind)
        {
            case TypeKind.Tag when !bare:
                why = $"tag {p.Type} holds nothing: write it bare, as a filter";
                return null;
            case TypeKind.Component or TypeKind.Tag or TypeKind.Prefab or TypeKind.Singleton when bare:
                return p.Not ? ParamRole.Without : ParamRole.With;
            case TypeKind.Component:
                return p.Mode is ParamMode.Ref or ParamMode.Out ? ParamRole.Write : ParamRole.Read;
            case TypeKind.Prefab:
                return ParamRole.MadeFrom;
            case TypeKind.Event:
                return p.Array ? ParamRole.Events : ParamRole.Event;
            case TypeKind.Stream:
                return ParamRole.Event;
            case TypeKind.Relation:
                return ParamRole.Relation;
            case TypeKind.Entity:
                return ParamRole.Entity;
            case TypeKind.Pixel:
                return ParamRole.Pixel;
            case TypeKind.Meshlet:
                return ParamRole.Meshlet;
            case TypeKind.Corner:
                return ParamRole.Corner;
            case TypeKind.GridPoint:
                return ParamRole.Point;
            case TypeKind.Struct when corners && p.Mode is not (ParamMode.Ref or ParamMode.Out):
                return ParamRole.Row;
            case TypeKind.Backdrop when p.Mode == ParamMode.In:
                return ParamRole.Backdrop;
            case TypeKind.Backdrop:
                why = "the backdrop is read: write 'in Backdrop b'";
                return null;
            case TypeKind.Scalar when counters > 0:
                bool group = counters == 2;
                counters--;
                if (p.Type is "uint" or "int")
                    return group ? ParamRole.Group : ParamRole.Thread;
                why = $"a thread's number is a uint, not {p.Type}";
                return null;
            case TypeKind.Scalar:
                return ParamRole.Passed;
            default:
                why = $"{p.Type} is a {type.Kind.ToString().ToLowerInvariant()}: a system takes components, tags, prefabs, events, relations and numbers its list passes";
                return null;
        }
    }

    /// <summary>What the parameters together run over; <paramref name="clash"/> when two of them want different things.</summary>
    private static Runs Domain(List<ParamUse> uses, bool threads, bool groups, out string? clash)
    {
        clash = null;
        bool Has(params ParamRole[] roles) => uses.Any(u => Array.IndexOf(roles, u.Role) >= 0);
        bool entityShaped = Has(ParamRole.Read, ParamRole.Write, ParamRole.With, ParamRole.Without, ParamRole.MadeFrom, ParamRole.Events);
        int events = uses.Count(u => u.Role == ParamRole.Event);
        int relations = uses.Count(u => u.Role == ParamRole.Relation);
        bool entity = Has(ParamRole.Entity);
        if (Has(ParamRole.Meshlet, ParamRole.Corner, ParamRole.Point))
        {
            if (threads || groups || events > 0 || relations > 0 || Has(ParamRole.Events, ParamRole.Passed, ParamRole.Pixel, ParamRole.Backdrop))
                clash = "geometry shapes the entities it draws: it takes their components, tags and prefabs";
            else if (!entityShaped)
                clash = "geometry draws entities: name a component, tag or prefab they have";
            return Has(ParamRole.Meshlet) ? Runs.Meshlets : Has(ParamRole.Corner) ? Runs.Corners : Runs.Points;
        }

        if (Has(ParamRole.Pixel))
        {
            if (threads || groups || events > 0 || relations > 0 || Has(ParamRole.Events, ParamRole.Passed))
                clash = "a look runs over the pixels of the entities it draws: it takes their components, tags and prefabs, and the backdrop";
            else if (!entityShaped)
                clash = "a look draws entities: name a component, tag or prefab they have";
            return Runs.Pixels;
        }

        if (Has(ParamRole.Backdrop))
            clash = "only a look reads the backdrop";
        if (threads || groups)
        {
            if (entityShaped || entity || events > 0 || relations > 0)
                clash = "a counted system runs over numbers: it takes only its list's numbers";
            return threads ? Runs.Threads : Runs.Groups;
        }

        if (events > 0)
        {
            if (events > 1)
                clash = "a system runs over one event stream";
            else if (entityShaped || entity || relations > 0)
                clash = "a system over events takes only the event: reach entities through the event's fields";
            return Runs.Events;
        }

        if (relations > 0)
        {
            if (relations > 1 || entityShaped)
                clash = "a system over a relation takes its row and its owner";
            return Runs.Relations;
        }

        if (entityShaped || entity)
            return Runs.Entities;
        return Runs.Once;
    }

    /// <summary>The checks that need the whole shape: entities, owners, event arrays, <c>[Where]</c>, settings and what it returns.</summary>
    private static void Check(FrameProgram program, FrameFunction function, Runs runs, List<ParamUse> uses, XsAttribute? where, Action<int, string> problem)
    {
        FunctionItem item = function.Item;
        int entities = uses.Count(u => u.Role == ParamRole.Entity);
        if (entities > 1)
            problem(item.Line, "a system runs over one entity at a time: one 'Entity' parameter");
        for (int k = 0; k < uses.Count && runs == Runs.Relations; k++)
            if (uses[k].Role == ParamRole.Entity)
                uses[k] = uses[k] with { Role = ParamRole.Owner };
        if (runs == Runs.Entities && entities == 1 && uses.All(u => u.Role is ParamRole.Entity or ParamRole.Passed))
            problem(item.Line, "a system over every entity: name a component, tag or prefab they have");
        foreach (ParamUse use in uses.Where(u => u.Role == ParamRole.Events))
            if (use.Type?.Item is EventItem e && !FrameTypes.FirstFieldIsEntity(e, program.ModuleOf(use.Type).File.Text))
                problem(use.Param.Line, $"'{use.Param.Type}[]' groups events by the entity their first field names: {use.Param.Type}'s first field is not an Entity");
        if (where is not null && runs != Runs.Entities)
            problem(where.Line, "[Where] filters entities by an indexed component: only a system over entities takes it");

        bool geometry = runs is Runs.Meshlets or Runs.Corners or Runs.Points;
        string[] allowed = geometry ? GeometrySettings : runs == Runs.Pixels ? LookSettings : SystemSettings;
        foreach (XsAttribute attribute in item.AttributeList.Where(a => Array.IndexOf(allowed, a.Name) < 0))
            problem(attribute.Line, $"[{attribute.Name}] is not {(geometry ? "a geometry" : runs == Runs.Pixels ? "a look's" : "a system's")} setting");

        TypeKind? returns = program.Type(function.Module, item.Return)?.Kind;
        if (runs == Runs.Pixels)
        {
            if (!FrameTypes.IsColour(item.Return))
                problem(item.Line, $"a look returns its colour, not {item.Return}");
        }
        else if (geometry)
        {
            if (item.Return != (runs == Runs.Points ? "float3" : "void"))
                problem(item.Line, runs == Runs.Points ? $"a [Grid] function returns where its point is, a float3, not {item.Return}" : $"geometry returns nothing, not {item.Return}");
        }
        else if (item.Return is not ("void" or "bool") && !(returns == TypeKind.Enum && runs == Runs.Once))
            problem(item.Line, returns == TypeKind.Enum
                ? "only a system that runs once returns an enum; one over many returns bool: true if any did"
                : $"a system returns void, bool or (run once) an enum, not {item.Return}");
    }
}
