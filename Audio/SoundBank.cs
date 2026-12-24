namespace Xanadu.Audio;

/// <summary>A fixed set of short sounds by number, each decoded once, at first use or ahead by <see cref="Prepare"/>.</summary>
public sealed class SoundBank(IReadOnlyList<string> files, Func<AudioEngine?> engine, Func<string, string>? pathResolver = null) : IDisposable
{
    private readonly AudioSample?[] _samples = new AudioSample?[files.Count];
    private readonly bool[] _failed = new bool[files.Count];
    private bool _disposed;

    /// <summary>The sound numbered <paramref name="index"/>; null when there is none, its file can't be read or there is no engine.</summary>
    public AudioSample? this[uint index]
    {
        get
        {
            if (_disposed || index >= (uint)files.Count || _failed[index])
                return null;
            if (_samples[index] is null && engine() is { } to)
            {
                _samples[index] = to.LoadSample(pathResolver?.Invoke(files[(int)index]) ?? files[(int)index]);
                _failed[index] = _samples[index] is null;
            }
            return _samples[index];
        }
    }

    /// <summary>Decodes every sound up front, so that the first use of one never stalls.</summary>
    public void Prepare()
    {
        for (uint i = 0; i < files.Count; i++)
            _ = this[i];
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (AudioSample? sample in _samples)
            sample?.Dispose();
        Array.Clear(_samples);
    }
}
