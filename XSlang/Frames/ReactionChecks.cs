namespace XSlang.Frames;

/// <summary>
/// What only the whole program tells of its reactions: that an entity has the fields its reactions drive, that a motion
/// can move them, that one block of reactions drives each, and that something calls <c>React()</c>.
/// </summary>
internal static class ReactionChecks
{
    private const string StateModule = "engine.react";

    public static void Check(FrameProgram program, IReadOnlyList<ReactedFile> files)
    {
        Dictionary<(string Module, string Name), Reactive> prefabs = [];
        List<(FrameModule Module, Reactive One)> all = [];
        foreach (ReactedFile file in files)
        {
            if (program.Modules.FirstOrDefault(m => m.File.Label == file.Label) is not { } module)
                continue;
            foreach (Reactive one in file.Reacting)
            {
                all.Add((module, one));
                if (one.Prefab is { } prefab)
                    prefabs[(module.Name, prefab.Name)] = one;
            }

            if (!program.Modules.Any(m => m.Name == StateModule))
                program.Problem(module, file.Reacting[0].Blocks[0].Line, $"reactions keep their state in {StateModule}: write 'using {StateModule} as react;'");
            else if (!program.Functions.Any(f => f.Item.Calls.Any(c => c.Name == SceneReactions.List && program.Resolve(f.Module, c.Alias, c.Name)?.Module == module)))
                program.Problem(module, file.Reacting[0].Blocks[0].Line, $"nothing calls {SceneReactions.List}(), which runs this module's reactions: call it in Frame(), after input and before layout");
        }

        foreach ((FrameModule module, Reactive one) in all)
            Check(program, module, one, prefabs);
    }

    private static void Check(FrameProgram program, FrameModule module, Reactive one, Dictionary<(string, string), Reactive> prefabs)
    {
        FrameType? made = program.Type(module, one.Prefab?.Name ?? one.Node!.Prefab);
        if (made is not { Kind: TypeKind.Prefab })
            made = null;
        HashSet<FrameType> has = [.. made is null ? [] : FramePrefabs.Parts(program, made).Select(p => p.Type)];
        foreach (SceneMember member in one.Node?.Members ?? [])
            if ((program.Type(module, member.Type) ?? program.Returned(module, member.Type)) is { } type)
                has.Add(type);
        if (one.Node is not null && made is null && program.Type(module, one.Node.Prefab) is { } bare)
            has.Add(bare);

        // The prefab it is made from, and those that one is built on, which may react too.
        List<Reactive> below = [.. (made is null ? [] : FramePrefabs.Chain(program, made)).Skip(one.Prefab is null ? 0 : 1)
            .Select(p => prefabs.GetValueOrDefault((p.Module!, p.Name))).OfType<Reactive>()];
        if (one.Prefab is not null && below.Count > 0)
            program.Problem(module, one.Blocks[0].Line, $"{one.Name} is built on {below[0].Name}, which reacts already (line {below[0].Blocks[0].Line}): put the reactions in one of them");
        if (one.Blocks.SelectMany(b => b.Steps).OfType<LetterStep>().FirstOrDefault() is { } each
            && below.Exists(b => b.Blocks.SelectMany(x => x.Steps).Any(s => s is LetterStep)))
            program.Problem(module, each.Line, $"{one.Name}: {below[0].Name} drives its letters already");

        foreach (DriveStep drive in one.Drives)
        {
            (string component, string field) = Lane.Split(module, drive.Target);
            FrameType? type = program.Type(module, component);
            void Problem(string message) => program.Problem(module, drive.Line, message);
            if (type is not { Kind: TypeKind.Component })
                Problem($"{component} is no component: a reaction drives 'Component.field'");
            else if (!has.Contains(type))
                Problem($"{one.Name} has no {component} to drive");
            else if (Field(program, type, field) is not { } found)
                Problem($"{component} has no field {field.Split('.')[0]}");
            else if (drive.Motion is not null && !found.Type.StartsWith("float", StringComparison.Ordinal) && !found.Type.StartsWith("half", StringComparison.Ordinal))
                Problem($"{drive.Target} is {found.Type}, which no motion can move: write it without ': {drive.Motion}'");
            else if (below.SelectMany(b => b.Drives.Select(d => (By: b, d.Target, d.Line))).FirstOrDefault(d => Tail(d.Target) == Tail(drive.Target)) is { By: { } by } taken)
                Problem($"{by.Name} drives {drive.Target} already (line {taken.Line})");
        }
    }

    private static SingletonField? Field(FrameProgram program, FrameType type, string field) =>
        FrameFields.Of(program, type).FirstOrDefault(f => f.Name == field.Split('.')[0]);

    /// <summary>A target without its module's alias, which another file may call something else.</summary>
    private static string Tail(string target)
    {
        string[] names = target.Split('.');
        return string.Join('.', names.SkipWhile(n => !char.IsUpper(n[0])));
    }
}
