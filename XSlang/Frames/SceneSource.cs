using System.Globalization;

namespace XSlang.Frames;

/// <summary>What writing a value back into a scene's source came to: the new text, or why the source was left alone.</summary>
/// <param name="Line">The line written, or the one that sets the value instead.</param>
public readonly record struct SceneWrite(string? Text, string? Refused, int Line);

/// <summary>
/// Writes a changed field back into the <c>scene</c> it was written in. Only the numbers that changed are replaced:
/// comments, spacing and every other value stay as they were. A value that isn't a plain number is left to the code that
/// works it out.
/// </summary>
public static class SceneSource
{
    /// <summary>Sets a field of one of a scene's entities.</summary>
    /// <param name="number">The entity's number in the scene (<see cref="SceneBlockItem.Nodes"/>).</param>
    /// <param name="shape">The scene's shape when the entity was spawned (<see cref="SceneBlockItem.Shape"/>); null when the number is of the text as it stands.</param>
    /// <param name="component">The component's own name, without its module's.</param>
    /// <param name="fields">The component's fields, in the order it declares them.</param>
    /// <param name="field">Which of them.</param>
    /// <param name="value">Its new value, a number for each channel.</param>
    public static SceneWrite Set(string text, string scene, int number, uint? shape, string component, IReadOnlyList<string> fields, int field, ReadOnlySpan<double> value)
    {
        XsFile file = FrameParser.ParseFile(scene, text, []);
        if (file.Items.OfType<SceneBlockItem>().FirstOrDefault(s => s.Name == scene) is not { } block)
            return new SceneWrite(null, $"scene {scene} can't be read here", 0);
        if (shape is not null && block.Shape != shape || block.Nodes.ElementAtOrDefault(number) is not { } node)
            return new SceneWrite(null, $"scene {scene} has other entities now: RESET spawns them", block.Line);
        if (node.Members.FirstOrDefault(m => m.Type[(m.Type.LastIndexOf('.') + 1)..] == component) is not { } member)
            return new SceneWrite(null, $"{node.Name ?? node.Prefab} gets {component} from {node.Prefab} or a function", node.Line);

        IReadOnlyList<Token> tokens = file.Tokens;
        if (Argument(tokens, member, fields, field) is not (var at, null))
            return new SceneWrite(Added(text, tokens, member, fields, field, Written(value)), null, member.Line);
        if (Numbers(tokens, at.From, at.To) is not { } numbers || numbers.Count != value.Length)
            return new SceneWrite(null, $"{component}.{fields[field]} is worked out by code: {text[tokens[at.From].Start..tokens[at.To - 1].End]}", tokens[at.From].Line);

        string written = text;
        for (int k = numbers.Count - 1; k >= 0; k--)
        {
            (int from, int to) = numbers[k];
            Token last = tokens[to - 1];
            string suffix = last.Text[last.Text.TrimEnd('u', 'U', 'f', 'F', 'h', 'H').Length..];
            string old = text[tokens[from].Start..(last.End - suffix.Length)].Replace(" ", "");
            if (!double.TryParse(old, NumberStyles.Float, CultureInfo.InvariantCulture, out double was) || (float)was != (float)value[k])
                written = $"{written[..tokens[from].Start]}{Written(value[k])}{suffix}{written[last.End..]}";
        }

        return new SceneWrite(written, null, tokens[at.From].Line);
    }

    /// <summary>A field of one of a scene's entities written as <paramref name="written"/>, whatever stood there; null when the entity has no such component of its own.</summary>
    internal static string? Write(string text, string scene, int number, string component, IReadOnlyList<string> fields, int field, string written)
    {
        XsFile file = FrameParser.ParseFile(scene, text, []);
        if (file.Items.OfType<SceneBlockItem>().FirstOrDefault(s => s.Name == scene)?.Nodes.ElementAtOrDefault(number) is not { } node || SceneEdit.MemberOf(node, component) is not { } member)
            return null;
        IReadOnlyList<Token> tokens = file.Tokens;
        return Argument(tokens, member, fields, field) is (var at, null)
            ? $"{text[..tokens[at.From].Start]}{written}{text[tokens[at.To - 1].End..]}" : Added(text, tokens, member, fields, field, written);
    }

    /// <summary>The tokens a component's field is given by; without any, where in the text it goes and what comes before it there.</summary>
    private static ((int From, int To) At, (int Place, string Lead, string Tail)? New) Argument(IReadOnlyList<Token> tokens, SceneMember member, IReadOnlyList<string> fields, int field)
    {
        int open = member.From;
        while (open < member.To && !tokens[open].Is("("))
            open++;
        // `Component;` and `Component();` take the field as their first argument, others after their last.
        if (open == member.To)
            return (default, (tokens[member.To - 1].End, "(", ")"));
        List<(int From, int To)> given = Arguments(tokens, open, member.To - 1);
        int positional = given.TakeWhile(a => !Named(a)).Count();
        if (field < positional)
            return (given[field], null);
        foreach ((int From, int To) argument in given.Skip(positional))
            if (tokens[argument.From].Is(fields[field]))
                return ((argument.From + 2, argument.To), null);
        return (default, (tokens[member.To - 1].Start, given.Count == 0 ? "" : ", ", ""));

        bool Named((int From, int To) a) => a.To - a.From > 2 && tokens[a.From].IsWord && tokens[a.From + 1].Is(":");
    }

    private static string Added(string text, IReadOnlyList<Token> tokens, SceneMember member, IReadOnlyList<string> fields, int field, string written)
    {
        (int place, string lead, string tail) = Argument(tokens, member, fields, field).New!.Value;
        return $"{text[..place]}{lead}{fields[field]}: {written}{tail}{text[place..]}";
    }

    /// <summary>The arguments between the parentheses at tokens <paramref name="open"/> and <paramref name="close"/>.</summary>
    private static List<(int From, int To)> Arguments(IReadOnlyList<Token> tokens, int open, int close)
    {
        List<(int From, int To)> arguments = [];
        int from = open + 1, depth = 0;
        for (int k = from; k <= close; k++)
        {
            if (depth == 0 && (k == close || tokens[k].Is(",")))
            {
                if (k > from)
                    arguments.Add((from, k));
                from = k + 1;
                continue;
            }

            depth += tokens[k].Is("(") || tokens[k].Is("[") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") ? -1 : 0;
        }

        return arguments;
    }

    /// <summary>The numbers of <c>3</c>, <c>-0.5</c> or <c>float2(640, -8)</c>, signs with them; null for anything worked out.</summary>
    private static List<(int From, int To)>? Numbers(IReadOnlyList<Token> tokens, int from, int to)
    {
        if (Number(from, to))
            return [(from, to)];
        if (to - from < 4 || !tokens[from].IsWord || !tokens[from + 1].Is("(") || !tokens[to - 1].Is(")")
            || tokens[from].Text.TrimEnd('2', '3', '4') is not ("float" or "half" or "int" or "uint"))
            return null;
        List<(int From, int To)> lanes = Arguments(tokens, from + 1, to - 1);
        return lanes.All(l => Number(l.From, l.To)) ? lanes : null;

        bool Number(int a, int b) => b - a == 1 && tokens[a].Kind == TokenKind.Number
            || b - a == 2 && tokens[a].Is("-") && tokens[a + 1].Kind == TokenKind.Number;
    }

    private static string Written(double value) => ((float)value).ToString("0.######", CultureInfo.InvariantCulture);

    private static string Written(ReadOnlySpan<double> value)
    {
        string[] lanes = new string[value.Length];
        for (int k = 0; k < lanes.Length; k++)
            lanes[k] = Written(value[k]);
        return lanes.Length == 1 ? lanes[0] : $"float{lanes.Length}({string.Join(", ", lanes)})";
    }
}
