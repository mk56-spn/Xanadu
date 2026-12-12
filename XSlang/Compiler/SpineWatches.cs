namespace XSlang.Compiler;

/// <summary>
/// What an IDE build watches in the code it compiles, by site: its loops (<see cref="SpineLoopGuards"/>), its asserts
/// (<see cref="SpineAsserts"/>) and its indexes into pools and lists (<see cref="SpineBounds"/>). A game's build has
/// none, and its asserts are dropped.
/// </summary>
internal sealed class SpineWatches(bool watched)
{
    private readonly Dictionary<string, string> _buffers = [];

    public List<SpineSite>? Loops { get; } = watched ? [] : null;

    public List<SpineSite>? Asserts { get; } = watched ? [] : null;

    public List<SpineSite>? Bounds { get; } = watched ? [] : null;

    /// <summary>Every <c>pool Buffer</c> of the program, checked wherever it is indexed: its rows over every slot.</summary>
    public void Buffers(XsProgram program)
    {
        foreach (XsFile file in program.Files)
        {
            foreach (PoolItem pool in file.Items.OfType<PoolItem>())
            {
                if (pool.Kind != PoolKind.Surface)
                    _buffers[pool.Name] = $"{pool.Name}.count * {pool.Name}.rows";
            }
        }
    }

    /// <summary>
    /// <paramref name="code"/> (at <paramref name="start"/> in <paramref name="file"/>) as the build compiles it;
    /// <paramref name="lists"/> are the system's own, checked beside the buffers.
    /// </summary>
    public string Code(string code, XsFile file, int start, IReadOnlyList<SpineLocalList>? lists = null)
    {
        if (Loops is not null)
            code = SpineLoopGuards.Guard(code, file.Text, start, file.Label, Loops);
        code = SpineAsserts.Rewrite(code, file.Text, start, file.Label, Asserts);
        if (Bounds is null)
            return code;
        IReadOnlyDictionary<string, string> reach = _buffers;
        if (lists is { Count: > 0 })
        {
            var both = new Dictionary<string, string>(_buffers);
            foreach (SpineLocalList list in lists)
                both[list.Name] = list.Capacity;
            reach = both;
        }
        return SpineBounds.Rewrite(code, file.Text, start, file.Label, reach, Bounds);
    }
}
