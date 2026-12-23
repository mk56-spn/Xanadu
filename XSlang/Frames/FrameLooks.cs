namespace XSlang.Frames;

/// <summary>
/// Looks (§5.1): a function over the pixels of the entities it draws, its colour returned. Lowered to a function of its
/// own with the body as written, and a fragment system that blends what it returns into the entity's target. A component
/// with an array in it is given where it is, not copied, so a pixel loads only what it reads of it: copying a line of text
/// costs a pixel thousands of cycles.
/// </summary>
internal static class FrameLooks
{
    internal static readonly string[] Blends = ["Mix", "Premultiplied", "Add", "Multiply", "Max", "Replace"];

    public static void Check(FrameProgram program, FrameFunction look)
    {
        if (look.Role != FunctionRole.Look)
            return;
        void Problem(int line, string message) => program.Problem(look.Module, line, $"{look.Name}: {message}");
        foreach (ParamUse use in look.Shape!.Params.Where(p => p.Role == ParamRole.Write))
            Problem(use.Param.Line, $"a look only draws: take 'in {use.Param.Type}', not '{use.Param.Mode.ToString().ToLowerInvariant()}'");
        if (look.Setting("Blend") is not { } blend)
            return;
        if (Array.IndexOf(Blends, blend.Value?.Trim()) < 0)
            Problem(blend.Line, $"[Blend({blend.Value})]: a look blends by {string.Join(", ", Blends)}");
        else if (look.Setting("Opaque") is not null)
            Problem(blend.Line, "an [Opaque] look covers what is behind it, so it takes no [Blend]");
    }

    /// <summary>The function that holds a look's body.</summary>
    public static string Function(FrameFunction look) => $"_spineLook_{look.Name}";

    /// <summary>The entities it draws, as the old syntax's <c>each fragment px of entity e</c>.</summary>
    public static Domain Domain(FrameProgram program, FrameFunction look) => new FragmentDomain(Pixel(look), FrameCallText.EntityName(look), Columns(program, look),
        [.. look.Shape!.Params.Where(p => p.Role is ParamRole.With or ParamRole.MadeFrom).Select(p => p.Type!.Name)],
        [.. look.Shape!.Params.Where(p => p.Role == ParamRole.Without).Select(p => p.Type!.Name)]);

    /// <summary>The look's body, on the line it was written on.</summary>
    public static string Text(FrameProgram program, FrameFunction look)
    {
        IEnumerable<string> takes = Arguments(program, look).Select(a => $"{a.Type} {a.Name}");
        var body = new CallBodyRewrite(program, look, null, (_, _, _, _) => { });
        FunctionItem item = look.Item;
        return $"float4 {Function(look)}({string.Join(", ", takes)}) {{"
            + body.Text(item.BodyTokens.Start.Value, item.BodyTokens.End.Value, item.Body.Start, item.Body.End) + "}";
    }

    /// <summary>What its fragment system does: the look's colour blended into the target.</summary>
    public static string Merge(FrameProgram program, FrameFunction look)
    {
        string blend = look.Setting("Opaque") is not null ? "replace" : look.Setting("Blend")?.Value?.Trim().ToLowerInvariant() ?? "mix";
        return $"merge {Function(look)}({string.Join(", ", Arguments(program, look).Select(a => a.Value ?? a.Name))}) into e.target with blend {blend};";
    }

    /// <summary>What the body is given, by the names it uses; with a value where the fragment system calls it something else.</summary>
    private static IEnumerable<(string Type, string Name, string? Value)> Arguments(FrameProgram program, FrameFunction look) =>
    [
        ("Entity", FrameCallText.EntityName(look), null),
        ("SpineFragmentInput", Pixel(look), null),
        .. Columns(program, look).Select(c => InPlace(program, look, c) ? ($"{c.Type}*", c.Name, $"_spineSeen{c.Name}") : (c.Type, c.Name, (string?)null)),
        .. look.Shape!.Params.Where(p => p.Role == ParamRole.Backdrop).Select(p => ("SpineBackdrop", p.Param.Name!, (string?)"backdrop")),
    ];

    /// <summary>The columns given where they are: those of components with an array.</summary>
    public static IEnumerable<string> InPlace(FrameProgram program, FrameFunction look) => Columns(program, look).Where(c => InPlace(program, look, c)).Select(c => c.Name);

    private static bool InPlace(FrameProgram program, FrameFunction look, Column column) =>
        FrameFields.Of(program, look.Shape!.Params.Where(p => p.Role == ParamRole.Read && p.Param.Name == column.Name).Select(p => p.Type!)
            .Concat(FramePrefabs.Reads(program, look).Where(r => r.Column == column.Name).Select(r => r.Component)).First()).Any(f => f.Size is not null);

    private static string Pixel(FrameFunction look) => look.Shape!.Params.First(p => p.Role == ParamRole.Pixel).Param.Name!;

    /// <summary>The components whose values it reads: those it names, and those of the fields it reads through a prefab.</summary>
    internal static IReadOnlyList<Column> Columns(FrameProgram program, FrameFunction look) =>
    [
        .. look.Shape!.Params.Where(p => p.Role == ParamRole.Read).Select(p => new Column(Access.In, p.Type!.Name, p.Param.Name!)),
        .. FramePrefabs.Reads(program, look).Select(r => new Column(Access.In, r.Component.Name, r.Column)),
    ];
}
