using System.Globalization;

namespace XSlang.Compiler;

/// <summary>
/// What a Spine program's items and system headers may say. A stack-language construct is refused with its file and
/// line instead of being silently ignored, and a uniform's attributes are checked before the plan reads them.
/// </summary>
internal static class SpineItemRules
{
    public static void Reject(Item item, string label)
    {
        string? what = item switch
        {
            ListItem => "list is a stack's: a Spine system declares its own lists inside its body, and a kept buffer is `pool Buffer`",
            ImageItem => "image is a stack's: the Spine draws into a `pool Surface`",
            ResourceItem => "resource isn't part of the Spine: use a component, uniform, inbox or outbox",
            QueryItem => "query is a stack's: the Spine lists entities with each entity e ...",
            BlockItem => "block is a stack's and isn't part of the Spine",
            TextureItem => "texture isn't part of the Spine: sample a bindless texture by index with sampleTexture(...)",
            UseItem use => $"the library call {use.Name}(...) is a stack's and isn't part of the Spine",
            _ => null,
        };
        if (what is not null)
            throw new XsError(label, item.Line, what);
    }

    public static void CheckUniform(UniformItem uniform, string label)
    {
        foreach (XsAttribute attr in uniform.AttributeList)
        {
            if (attr.Name == "Default")
            {
                if (attr.Value is null)
                    throw new XsError(label, attr.Line, $"[Default(...)] uniform {uniform.Name} takes a value");
                string[] parts = attr.Value.Split(',');
                if (parts.Length > 4)
                    throw new XsError(label, attr.Line, $"[Default(...)] uniform {uniform.Name} takes at most four numbers");
                foreach (string part in parts)
                    if (!float.TryParse(part.Trim().TrimEnd('u', 'U', 'f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                        throw new XsError(label, attr.Line, $"[Default({attr.Value})] uniform {uniform.Name}: '{part.Trim()}' isn't a number");
            }
            else if (attr.Name == "Options")
            {
                if (attr.Value is null || attr.Value.Trim().Trim('"').Length == 0)
                    throw new XsError(label, attr.Line, $"[Options(...)] uniform {uniform.Name} takes a quoted list of choices: [Options(\"a|b\")]");
            }
            else
                throw new XsError(label, attr.Line, $"uniform {uniform.Name} takes [Default(...)] or [Options(\"a|b\")]; not [{attr.Name}]");
        }
    }

    public static void CheckSystem(SystemItem sys, string label, string text, IReadOnlySet<string> relations)
    {
        if (sys.Group is { } group)
            throw new XsError(label, sys.Line, $"{sys.Name} says of {group}: groups are the stack language's; the Spine orders systems by what their code reads and writes and by after");
        if (sys.LaunchedBy is { } commands)
            throw new XsError(label, sys.Line, $"{sys.Name} is launched by {commands}: block Commands is the stack language's and isn't part of the Spine");
        if (sys.Fitted is not null)
            throw new XsError(label, sys.Line, $"{sys.Name} takes [Fitted(...)]: fitted draws are a stack fixture's, not the Spine's");
        if (sys.Domain is HostCopiesDomain)
            throw new XsError(label, sys.Line, $"{sys.Name} takes each copies given by host: host draws are the stack language's; count a system's threads with each i < n");
        if (sys.Domain is RowDomain)
            throw new XsError(label, sys.Line, $"{sys.Name} runs each row in a list: that is the stack language's; the Spine runs each i < n over its systems' lists");
        if (sys.Domain is EntityDomain { Query: { } query })
            throw new XsError(label, sys.Line, $"{sys.Name} runs from {query}: from query is the stack language's; the Spine queries with each entity e ...");
        if (sys.Reads.Count > 0 || sys.Writes.Count > 0)
            throw new XsError(label, sys.Line, $"{sys.Name} says in/out in its header: the Spine orders systems by what their compiled code reads and writes, so its headers take no in or out");
        if (sys.Domain is not FragmentDomain && (sys.Stencil is not null || sys.Opaque || sys.OrderDepth || sys.ReadsBackdrop))
            throw new XsError(label, sys.Line, $"{sys.Name} takes [Stencil], [Opaque], [OrderDepth] or reads backdrop, which only a fragment system (each fragment px of entity e) does");
        if (sys.Draws && sys.Domain is not MeshletDomain)
            throw new XsError(label, sys.Line, $"{sys.Name} draws with raster, which is the stack language's; the Spine draws with each meshlet, each corner or each fragment");
        if (sys.Domain is MeshletDomain meshlet)
        {
            if (sys.Launch is not null)
                throw new XsError(label, sys.Line, $"{sys.Name} launches with launch: launch is the stack language's mesh draw; the Spine draws meshlets from a look's draw prep");
            if (meshlet.Shape is { } shape)
                throw new XsError(label, sys.Line, $"{sys.Name} writes each meshlet m ({shape}): the Shape meshlet is the stack language's; write each meshlet m (corners, triangles)");
            if (meshlet.Counts is not null)
                throw new XsError(label, sys.Line, $"{sys.Name} counts its meshlets with counts: counts is the stack language's; the Spine meshlets come from the look's draw prep");
        }
        if (sys.After.Count > 0 && sys.Domain is (FragmentDomain or MeshletDomain or CornerDomain or PointGridDomain or HostCopiesDomain))
            throw new XsError(label, sys.Line, $"{sys.Name} says after: after orders Doll 1 compute systems, not draws");
        if (sys.Domain is GroupsDomain groups && !GroupThreads(groups.GroupSize))
            throw new XsError(label, sys.Line, $"{sys.Name}: groups {groups.Count} of {groups.GroupSize}: a group's size is a whole number of threads, 1 to 1024");
        if (sys.Domain is IndexDomain { Group: { } size } && !GroupThreads(size))
            throw new XsError(label, sys.Line, $"{sys.Name}: groups of {size}: a group's size is a whole number of threads, 1 to 1024");
        if (sys.Repeat is { } repeat)
        {
            string count = repeat.Count.Trim();
            int at = count.LastIndexOf(" max ", StringComparison.Ordinal);
            if (at >= 0)
            {
                string bound = count[(at + 5)..].Trim();
                if (!int.TryParse(bound, NumberStyles.None, CultureInfo.InvariantCulture, out int most) || most < 1)
                    throw new XsError(label, sys.Line, $"{sys.Name}: repeat {repeat.Round} < {count}: max takes a whole number of rounds, at least 1; not '{bound}'");
            }
        }
        bool doll1 = sys.Domain is not (FragmentDomain or MeshletDomain or CornerDomain or PointGridDomain or HostCopiesDomain) && !sys.Draws;
        foreach (Statement stmt in sys.Statements)
        {
            if (stmt.Kind == StatementKind.Fragment)
                throw new XsError(label, stmt.Line, $"{sys.Name}: each fragment is the stack language's; write a separate system each fragment px of entity e (columns) {{ merge ... }}");
            if (stmt.Kind is StatementKind.Spawn or StatementKind.Add or StatementKind.Remove or StatementKind.Despawn && !doll1)
            {
                if (stmt.Kind is StatementKind.Add or StatementKind.Remove && MentionsRelation(text, stmt, relations))
                    continue;
                string verb = stmt.Kind.ToString().ToLowerInvariant();
                throw new XsError(label, stmt.Line, $"{sys.Name}: {verb} changes the world, which only a Doll 1 compute system does (not a fragment, geometry or corner system)");
            }
        }
    }

    private static bool GroupThreads(string text) =>
        int.TryParse(text.Trim().TrimEnd('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out int threads) && threads is >= 1 and <= 1024;

    private static bool MentionsRelation(string text, Statement stmt, IReadOnlySet<string> relations)
    {
        List<Token> tokens = Lexer.Read(text[stmt.At.Start..stmt.At.End], "<statement>");
        return tokens.Count > 1 && tokens[1].IsWord && relations.Contains(tokens[1].Text);
    }
}
