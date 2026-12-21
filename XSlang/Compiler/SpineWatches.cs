namespace XSlang.Compiler;

/// <summary>
/// What an IDE build watches in the code it compiles, by site: its loops (<see cref="SpineLoopGuards"/>), its asserts
/// (<see cref="SpineAsserts"/>) and its indexes into pools, lists, outboxes and inboxes (<see cref="SpineBounds"/>). A
/// game's build has none, and its asserts are dropped.
/// </summary>
internal sealed class SpineWatches(bool watched)
{
    private readonly Dictionary<string, string> _buffers = [];

    public List<SpineSite>? Loops { get; } = watched ? [] : null;

    public List<SpineSite>? Asserts { get; } = watched ? [] : null;

    public List<SpineSite>? Bounds { get; } = watched ? [] : null;

    /// <summary>
    /// What is checked wherever it is indexed by name: every <c>pool Buffer</c> (its rows over every slot), every outbox
    /// (its rows; one the host sizes has <see cref="SpineOutbox.DefaultRows"/>) and every inbox (the rows the host sent
    /// this frame, <c>name.count</c>: past them is last frame's or nothing). What the compiler makes (<c>_spine…</c>)
    /// indexes itself and isn't checked.
    /// </summary>
    public void Reach(XsProgram program)
    {
        foreach (XsFile file in program.Files)
        {
            foreach (Item item in file.Items)
            {
                (string? name, string? capacity) = item switch
                {
                    PoolItem { Kind: not PoolKind.Surface } pool => (pool.Name, $"{pool.Name}.count * {pool.Name}.rows"),
                    OutboxItem { Size: { } rows } outbox => (outbox.Name, rows),
                    OutboxItem { HostSized: true } outbox => (outbox.Name, $"{SpineOutbox.DefaultRows}"),
                    InboxItem inbox => (inbox.Name, $"_spineCount_{inbox.Name}()"),
                    _ => (null, null),
                };
                if (name is not null && capacity is not null && !name.StartsWith("_spine", StringComparison.Ordinal))
                    _buffers[name] = capacity;
            }
        }
    }

    /// <summary>
    /// <paramref name="code"/> (at <paramref name="start"/> in <paramref name="file"/>) as the build compiles it;
    /// <paramref name="lists"/> are the system's own, and <paramref name="more"/> any other names it indexes (name to
    /// capacity), checked beside the buffers.
    /// </summary>
    public string Code(string code, XsFile file, int start, IReadOnlyList<SpineLocalList>? lists = null, IReadOnlyDictionary<string, string>? more = null)
    {
        if (Loops is not null)
            code = SpineLoopGuards.Guard(code, file.Text, start, file.Label, Loops);
        code = SpineAsserts.Rewrite(code, file.Text, start, file.Label, Asserts);
        if (Bounds is null)
            return code;
        IReadOnlyDictionary<string, string> reach = _buffers;
        HashSet<string>? keep = null;
        if (lists is { Count: > 0 } || more is { Count: > 0 })
        {
            var both = new Dictionary<string, string>(_buffers);
            keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (SpineLocalList list in lists ?? [])
            {
                both[list.Name] = list.Capacity;
                keep.Add(list.Name);
            }
            foreach ((string name, string capacity) in more ?? new Dictionary<string, string>())
            {
                both[name] = capacity;
                keep.Add(name);
            }
            reach = both;
        }
        return SpineBounds.Rewrite(code, file.Text, start, file.Label, reach, Bounds, keep);
    }
}
