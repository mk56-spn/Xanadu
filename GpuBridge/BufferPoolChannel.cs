namespace Xanadu.GpuBridge;

/// <summary>
/// The <c>pool Buffer</c> half of <see cref="GpuBridgeChannel"/>: whole-buffer fills going up, and the bytes asked
/// back coming down, each handed over once.
/// </summary>
internal sealed class BufferPoolChannel
{
    private readonly Dictionary<string, byte[]> _fills = new(StringComparer.Ordinal);
    private readonly List<StagedBuffer> _staged = [];
    private readonly List<string> _asked = [];
    private readonly List<string> _askedTaken = [];
    private readonly Dictionary<string, byte[]> _answers = new(StringComparer.Ordinal);

    public void Set(string name, ReadOnlySpan<byte> bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _fills[name] = bytes.ToArray();
    }

    public void Ask(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_asked.Contains(name))
            _asked.Add(name);
    }

    public byte[]? Take(string name) => _answers.Remove(name, out byte[]? bytes) ? bytes : null;

    public IReadOnlyList<StagedBuffer> TakeStaged()
    {
        _staged.Clear();
        foreach ((string name, byte[] bytes) in _fills)
            _staged.Add(new StagedBuffer(name, bytes));
        _fills.Clear();
        return _staged;
    }

    public IReadOnlyList<string> TakeAsked()
    {
        _askedTaken.Clear();
        _askedTaken.AddRange(_asked);
        _asked.Clear();
        return _askedTaken;
    }

    public void Publish(string name, ReadOnlySpan<byte> bytes) => _answers[name] = bytes.ToArray();
}
