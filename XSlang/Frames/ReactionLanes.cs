namespace XSlang.Frames;

/// <summary>
/// What one entity's reactions drive: a lane a field, a drive a letter effect. A lane is read, written and moved by the
/// same code whichever it is; only where it is kept differs.
/// </summary>
internal sealed class ReactionLanes
{
    public const int MostFields = 16, MostLetters = 2;

    private readonly Dictionary<string, Lane> _byKey = new(StringComparer.Ordinal);

    public ReactionLanes(string label, Reactive one)
    {
        foreach (ReactionStep step in one.Blocks.SelectMany(b => b.Steps))
            if (step is DriveStep or LetterStep)
                Add(step);
        Fields = [.. _byKey.Values.Where(l => l.Letters is null)];
        Letters = [.. _byKey.Values.Where(l => l.Letters is not null)];
        if (Fields.Count > MostFields)
            throw new XsError(label, one.Line, $"{one.Name} drives {Fields.Count} fields: {MostFields} at most");
        if (Letters.Count > MostLetters)
            throw new XsError(label, Letters[MostLetters].Line, $"{one.Name} drives {Letters.Count} letter effects: {MostLetters} at most");
        Motions = Fields.Count == 0 ? null : $"{ReactionWriter.React}.{(one.Prefab is null ? "" : "Prefab")}Motions{(Fields.Count <= 4 ? 4 : MostFields)}";
    }

    public IReadOnlyList<Lane> Fields { get; }
    public IReadOnlyList<Lane> Letters { get; }
    public IEnumerable<Lane> All => Fields.Concat(Letters);

    /// <summary>The component the fields' lanes are in; null when none is driven.</summary>
    public string? Motions { get; }

    /// <summary>Which fields are driven, in order: lanes kept under another number belong to other fields.</summary>
    public uint Hash => string.Join(';', Fields.Select(f => f.Target)).Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619u));

    public Lane Of(ReactionStep step) => _byKey[Key(step)];

    private void Add(ReactionStep step)
    {
        string key = Key(step);
        if (!_byKey.TryGetValue(key, out Lane? lane))
            _byKey[key] = lane = new Lane(_byKey.Values.Count(l => l.Letters is null == step is DriveStep), step);
        if (((step as DriveStep)?.Motion ?? (step as LetterStep)?.Motion) is { } motion && !lane.Motions.Contains(motion))
            lane.Motions.Add(motion);
    }

    private static string Key(ReactionStep step) => step is LetterStep l
        ? $"each {l.Span}: {l.Effect}({string.Join(", ", l.Arguments)})" : ((DriveStep)step).Target;
}

/// <summary>One driven value.</summary>
/// <param name="number">Its place among the entity's fields, or among its letter effects.</param>
internal sealed class Lane(int number, ReactionStep first)
{
    private const string R = ReactionWriter.React;

    public int Line => first.Line;
    public LetterStep? Letters => first as LetterStep;

    /// <summary>Every motion written for it, by its number less 1; what it goes back by is the first.</summary>
    public List<string> Motions { get; } = [];

    public string Target => ((DriveStep)first).Target;
    public string Goal => $"_t{Id}";
    public string Motion => $"_m{Id}";
    public string Letter => $"_l{number}";
    private string Id => Letters is null ? $"{number}" : $"l{number}";

    /// <summary>The component of <paramref name="target"/> and what of it is driven: <c>ui.Pose.move.y</c> is <c>move.y</c> of <c>ui.Pose</c>.</summary>
    public static (string Component, string Field) Split(FrameModule module, string target)
    {
        int dot = target.IndexOf('.');
        if (module.Aliases.ContainsKey(target[..dot]) && target.IndexOf('.', dot + 1) is > 0 and int next)
            dot = next;
        return (target[..dot], target[(dot + 1)..]);
    }

    public string Base => Letters is null ? $"_rm->lanes[{number}].base" : $"{Letter}->base";
    public string Speed => Letters is null ? $"_rm->lanes[{number}].speed" : $"{Letter}->speed";

    /// <summary>The value now, as wide as a motion works on.</summary>
    public string Read(FrameModule module) => $"{R}.wide({Place(module)})";

    public string Write(FrameModule module, string value) => $"{R}.narrow({Place(module)}, {value});";

    private string Place(FrameModule module)
    {
        if (Letters is not null)
            return $"{Letter}->value";
        (string component, string field) = Split(module, Target);
        return $"at<{component}>(self)->{field}";
    }
}
