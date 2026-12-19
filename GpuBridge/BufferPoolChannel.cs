namespace Xanadu.GpuBridge;

/// <summary>
/// The <c>pool Buffer</c> half of <see cref="GpuBridgeChannel"/>: whole-buffer fills going up, and the bytes asked
/// back coming down, each handed over once.
/// </summary>
internal sealed class BufferPoolChannel
{
    private readonly Dictionary<string, byte[]> _fills = new(StringComparer.Ordinal);
    private readonly List<StagedBuffer> _staged = [];
    private readonly List<string> _requested = [];
    private readonly List<string> _requestedTaken = [];
    private readonly Dictionary<string, byte[]> _results = new(StringComparer.Ordinal);

    public void Set(string name, ReadOnlySpan<byte> bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _fills[name] = bytes.ToArray();
    }

    public void Request(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_requested.Contains(name))
            _requested.Add(name);
    }

    public byte[]? Take(string name) => _results.Remove(name, out byte[]? bytes) ? bytes : null;

    public IReadOnlyList<StagedBuffer> TakeStaged()
    {
        _staged.Clear();
        foreach ((string name, byte[] bytes) in _fills)
            _staged.Add(new StagedBuffer(name, bytes));
        _fills.Clear();
        return _staged;
    }

    public IReadOnlyList<string> TakeRequested()
    {
        _requestedTaken.Clear();
        _requestedTaken.AddRange(_requested);
        _requested.Clear();
        return _requestedTaken;
    }

    public void Publish(string name, ReadOnlySpan<byte> bytes) => _results[name] = bytes.ToArray();
}
