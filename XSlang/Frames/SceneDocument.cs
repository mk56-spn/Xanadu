namespace XSlang.Frames;

/// <summary>A file's text with a step's scenes written into it, and the keys of each scene's entities by their numbers there.</summary>
public sealed record SceneText(string Text, IReadOnlyDictionary<string, IReadOnlyList<uint>> Keys);

/// <summary>
/// One act on the scenes of a file, which undo and redo take whole. <paramref name="Group"/> is what its edits of the
/// running world share. <paramref name="After"/> is what the file's scenes are once it is done.
/// </summary>
public sealed record SceneStep(uint Group, string File, string Scene, IReadOnlyList<SceneChange> Changes, IReadOnlyList<LiveScene> After, SceneStep? Before)
{
    /// <summary>The file's text as of this step; null until it was worked out (<see cref="SceneDocument.Lowering"/>).</summary>
    public SceneText? Lowered { get; internal set; }
}

/// <summary>What writing a step into its file's text came to: the text, or why there is none.</summary>
public sealed record SceneLowered(SceneStep Step, SceneText? Text, string? Problem);

/// <summary>
/// The scenes of an editor's files while they are edited live: the document is the scenes and the steps that made them, and
/// the source is written from it when it is asked for. A step is done, undone and redone at once and reads no text;
/// <see cref="Lowering"/> makes the text, by the steps' own edits of the source, on any thread and while more is done.
/// </summary>
public sealed class SceneDocument
{
    private const uint PageSize = 0x1000, Pages = 0x1000;

    /// <summary>What each file started from, and what its text is now.</summary>
    private readonly Dictionary<string, SceneStep> _first = [], _written = [];
    private readonly Dictionary<string, SceneNames> _names = [];
    private readonly HashSet<uint> _used = [];
    private readonly List<SceneStep> _steps = [];
    private int _cursor;

    /// <summary>The steps before this one can't be undone: the text they were done to is gone.</summary>
    private int _floor;

    /// <exception cref="XsError">A file doesn't read.</exception>
    public SceneDocument(IEnumerable<(string File, string Text)> files)
    {
        foreach ((string file, string text) in files)
            Start(file, text, LiveScene.Read(text));
    }

    public bool CanUndo => _cursor > _floor;
    public bool CanRedo => _cursor < _steps.Count;

    /// <summary>The scenes of <paramref name="file"/> as they are now.</summary>
    public IReadOnlyList<LiveScene> Scenes(string file) => Now(file).After;

    public SceneNames Names(string file) => _names[file];

    /// <summary>The file's text, as it was last written.</summary>
    public SceneText Written(string file) => _written[file].Lowered!;

    /// <summary>The files whose text isn't what their scenes are.</summary>
    public IEnumerable<string> Unwritten => _written.Where(w => !ReferenceEquals(Now(w.Key), w.Value)).Select(w => w.Key);

    /// <summary>How many steps, done or undone, lie between the files' texts and what their scenes are.</summary>
    public int Waiting => _written.Sum(w =>
    {
        List<SceneStep> now = Chain(Now(w.Key)), written = Chain(w.Value);
        int common = now.Zip(written).TakeWhile(p => ReferenceEquals(p.First, p.Second)).Count();
        return now.Count + written.Count - 2 * common;
    });

    private static List<SceneStep> Chain(SceneStep step)
    {
        List<SceneStep> chain = [];
        for (SceneStep? s = step; s is not null; s = s.Before)
            chain.Insert(0, s);
        return chain;
    }

    /// <summary>The step that made <paramref name="file"/>'s scenes what they are; one of no changes at the start.</summary>
    public SceneStep Now(string file)
    {
        for (int i = _cursor - 1; i >= 0; i--)
            if (_steps[i].File == file && Follows(_steps[i], file))
                return _steps[i];
        return _first[file];
    }

    /// <summary>A key no entity had yet.</summary>
    public uint NewKey()
    {
        uint key = PageSize;
        while (!_used.Add(key))
            key++;
        return key;
    }

    /// <summary>What a copy of <paramref name="node"/> xors its keys with (<see cref="CopyWidget"/>), so none was used yet.</summary>
    public uint NewPage(LiveNode node)
    {
        uint page = PageSize;
        while (node.Tree.Any(n => _used.Contains(n.Key ^ page)) && page < PageSize * Pages)
            page += PageSize;
        _used.UnionWith(node.Tree.Select(n => n.Key ^ page));
        return page;
    }

    /// <summary>
    /// Does <paramref name="changes"/> to a scene as one step; null, with why, when one can't be done. A step of the last
    /// one's group joins it. What was undone before can't be redone any more.
    /// </summary>
    public SceneStep? Do(uint group, string file, string scene, IReadOnlyList<SceneChange> changes, out string? refused)
    {
        SceneStep now = Now(file);
        if (After(now.After, scene, changes, _names[file], out refused) is not { } after)
            return null;
        _steps.RemoveRange(_cursor, _steps.Count - _cursor);
        bool joins = CanUndo && _steps[^1] is var last && last.Group == group && last.File == file && last.Scene == scene;
        SceneStep step = joins ? new(group, file, scene, Joined(now.Changes, changes), after, now.Before) : new(group, file, scene, changes, after, now);
        if (joins)
            _steps[^1] = step;
        else
            _steps.Add(step);
        _cursor = _steps.Count;
        return step;
    }

    /// <summary>Goes back before the last step, or on after the next; the step, or null when there is none.</summary>
    public SceneStep? Undo() => CanUndo ? _steps[--_cursor] : null;
    public SceneStep? Redo() => CanRedo ? _steps[_cursor++] : null;

    /// <summary>
    /// Work that writes <paramref name="file"/>'s scenes, as they are now, into its text. It uses nothing of the document
    /// that changes, so it may run on any thread; <see cref="Keep"/> takes what it came to.
    /// </summary>
    public Func<SceneLowered> Lowering(string file)
    {
        SceneStep now = Now(file), from = now;
        List<SceneStep> steps = [];
        for (; from.Lowered is null; from = from.Before!)
            steps.Insert(0, from);
        SceneText start = from.Lowered;
        return () => Written(now, start, steps);
    }

    /// <summary>Keeps a step's text, so the next one is written from there.</summary>
    public void Keep(SceneLowered lowered) => lowered.Step.Lowered ??= lowered.Text;

    /// <summary>The file's text is that of <paramref name="step"/> now.</summary>
    public void WrittenIs(SceneStep step) => _written[step.File] = step;

    /// <summary>
    /// The file's text was changed by something else, to <paramref name="text"/>. The steps since it was last written are
    /// done again on it if it has the same entities; false, and nothing is changed, when it hasn't or they can't be.
    /// </summary>
    public bool TextIs(string file, string text)
    {
        SceneStep written = _written[file];
        List<SceneStep> since = [];
        for (SceneStep? step = Now(file); !ReferenceEquals(step, written); step = step.Before)
        {
            if (step is null)
                return false; // Something the text has was undone.
            since.Insert(0, step);
        }

        IReadOnlyList<LiveScene> read;
        try
        {
            read = LiveScene.Read(text, name => Keys(written.After, name));
        }
        catch (Exception problem) when (problem is XsError or ArgumentOutOfRangeException)
        {
            return false;
        }

        if (read.Count != written.After.Count || read.Zip(written.After).Any(p => !p.First.Shaped(p.Second)))
            return false;
        SceneNames names = SceneNames.Of(text);
        List<SceneStep> again = [new SceneStep(0, file, "", [], read, null) { Lowered = Texted(text, read) }];
        foreach (SceneStep step in since)
        {
            if (After(again[^1].After, step.Scene, step.Changes, names, out _) is not { } after)
                return false;
            again.Add(step with { After = after, Before = again[^1], Lowered = null });
        }

        _steps.RemoveRange(_cursor, _steps.Count - _cursor);
        for (int i = 0; i < since.Count; i++)
            _steps[_steps.FindIndex(s => ReferenceEquals(s, since[i]))] = again[i + 1];
        int floor = _steps.FindLastIndex(s => s.File == file && !again.Contains(s, ReferenceEqualityComparer.Instance)) + 1;
        _floor = Math.Max(_floor, floor);
        (_written[file], _first[file], _names[file]) = (again[0], again[0], names);
        return true;
    }

    /// <summary>Whether a step was done to the text the file started from last.</summary>
    private bool Follows(SceneStep step, string file)
    {
        SceneStep from = step;
        while (from.Before is { } before)
            from = before;
        return ReferenceEquals(from, _first[file]);
    }

    /// <summary>One list of changes after another: a field set again and again, as a drag does, is set once.</summary>
    private static IReadOnlyList<SceneChange> Joined(IReadOnlyList<SceneChange> before, IReadOnlyList<SceneChange> after) =>
        before[^1] is SetField was && after is [SetField now] && (was.Key, was.Component, was.Field) == (now.Key, now.Component, now.Field) ? [.. before.SkipLast(1), now] : [.. before, .. after];

    private void Start(string file, string text, IReadOnlyList<LiveScene> scenes)
    {
        SceneStep first = new(0, file, "", [], scenes, null) { Lowered = Texted(text, scenes) };
        (_first[file], _written[file], _names[file]) = (first, first, SceneNames.Of(text));
        _used.UnionWith(scenes.SelectMany(s => s.Nodes).Select(n => n.Key));
    }

    private static SceneText Texted(string text, IReadOnlyList<LiveScene> scenes) =>
        new(text, scenes.ToDictionary(s => s.Name, s => (IReadOnlyList<uint>)[.. s.Nodes.Select(n => n.Key)]));

    private static IReadOnlyList<uint>? Keys(IReadOnlyList<LiveScene> scenes, string name) =>
        scenes.FirstOrDefault(s => s.Name == name) is { } scene ? [.. scene.Nodes.Select(n => n.Key)] : null;

    private static IReadOnlyList<LiveScene>? After(IReadOnlyList<LiveScene> scenes, string name, IReadOnlyList<SceneChange> changes, SceneNames names, out string? refused)
    {
        refused = $"there is no scene {name}";
        if (scenes.FirstOrDefault(s => s.Name == name) is not { } was)
            return null;
        LiveScene scene = was;
        foreach (SceneChange change in changes)
        {
            if (change.In(scene, names, out refused) is not { } next)
                return null;
            scene = next;
        }

        refused = null;
        return [.. scenes.Select(s => ReferenceEquals(s, was) ? scene : s)];
    }

    private static SceneLowered Written(SceneStep now, SceneText start, List<SceneStep> steps)
    {
        try
        {
            string text = start.Text;
            Dictionary<string, List<uint>> keys = start.Keys.ToDictionary(k => k.Key, k => k.Value.ToList());
            foreach (SceneStep step in steps)
                foreach (SceneChange change in step.Changes)
                {
                    SceneEdited edit = change.In(text, step.Scene, keys[step.Scene]);
                    if (edit.Text is not { } next)
                        return new SceneLowered(now, null, edit.Refused);
                    text = next;
                }

            // The text is only as good as what it reads back as.
            IReadOnlyList<LiveScene> read = LiveScene.Read(text);
            if (read.Count != now.After.Count)
                return new SceneLowered(now, null, "the source came out with other scenes");
            foreach ((LiveScene written, LiveScene meant) in read.Zip(now.After))
                if (!written.Says(meant) || !keys[meant.Name].SequenceEqual(meant.Nodes.Select(n => n.Key)))
                    return new SceneLowered(now, null, $"the source of scene {meant.Name} came out as something else");
            return new SceneLowered(now, Texted(text, now.After), null);
        }
        // Whatever it is, the edits are in the document still, and someone waits to hear why they aren't in the source.
        catch (Exception problem)
        {
            return new SceneLowered(now, null, problem.Message);
        }
    }
}
