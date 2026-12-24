using System.Text;

namespace XSlang.Frames;

/// <summary>
/// <c>cmd.EmitAfter(seconds, E(…))</c> (Docs/xslang/frame-lists.md §5.5): the event waits on an entity of its own until
/// <c>time</c> passes, and a system generated beside the event sends it before <c>Frame</c>. One sent in a <c>FixedStep</c>
/// waits in the game's time and is sent before the step it is due in. For each event sent so, its module's text takes on the
/// component that holds it, that system, and the list that calls it, of both clocks where there are two.
/// </summary>
internal static class FrameDelayed
{
    public const string Verb = "EmitAfter";

    /// <summary>What a generated list that runs before <c>Frame</c> is named by.</summary>
    public const string ListPrefix = "_spineDue_";

    /// <summary>And of one that runs before each step.</summary>
    public const string StepListPrefix = "_spineDueStep_";

    /// <summary>The component an event of <paramref name="type"/> waits in.</summary>
    public static string Component(FrameType type) => $"_spineLater_{Key(type)}";

    private static string Key(FrameType type) => $"{type.Module.Replace('.', '_')}_{type.Name}";

    /// <summary>The files with what each delayed event takes added at their ends; null when the program delays none.</summary>
    public static List<(string Label, string Text)>? Added(FrameProgram program, IReadOnlyList<(string Label, string Text)> files)
    {
        Dictionary<FrameModule, StringBuilder> added = [];
        foreach (FrameType type in Delayed(program))
        {
            FrameModule home = program.ModuleOf(type);
            if (!added.TryGetValue(home, out StringBuilder? text))
                added[home] = text = new StringBuilder();
            (string key, string held, string e) = (Key(type), Component(type), type.Name);
            text.Append($"\ncomponent {held} {{ float due; bool inStep; {e} row; }}")
                .Append($"\nvoid _spineDeliver_{key}(Entity e, in {held} later) {{ if (later.inStep != _spineInStep() || time < later.due) return; cmd.Emit({e}(= later.row)); cmd.Delete(e); }}")
                .Append($"\nvoid {ListPrefix}{key}() {{ _spineDeliver_{key}(); }}");
            if (program.Step is not null)
                text.Append($"\nvoid {StepListPrefix}{key}() {{ _spineDeliver_{key}(); }}");
        }

        return added.Count == 0 ? null
            : [.. files.Select(f => (f.Label, added.FirstOrDefault(a => a.Key.File.Label == f.Label) is { Value: { } more } ? $"{f.Text}{more}\n" : f.Text))];
    }

    /// <summary>Each event some command sends later, once; one whose command doesn't fit is left to <see cref="FrameCommands"/>.</summary>
    private static IEnumerable<FrameType> Delayed(FrameProgram program) => program.Functions
        .SelectMany(f => f.Commands.Where(c => c.Verb == Verb && c.Arguments.Count == 2)
            .Select(c => FrameCommands.TypeOf(program, f, c.Arguments[1])))
        .OfType<FrameType>().Where(t => t.Kind == TypeKind.Event).Distinct();
}
