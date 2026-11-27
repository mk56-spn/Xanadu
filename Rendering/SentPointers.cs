namespace Xanadu.Rendering;

/// <summary>
/// The pointer a resident tree sent with each of its last frames, by frame: a hit read back late names the frame it
/// tested, and this gives the pointer it tested then.
/// </summary>
internal sealed class SentPointers
{
    private readonly (uint Frame, Vector2 At)[] _ring = new (uint, Vector2)[16];

    public void Remember(uint frame, Vector2 at) => _ring[frame % _ring.Length] = (frame, at);

    public bool Find(uint frame, out Vector2 at)
    {
        (uint sent, at) = _ring[frame % _ring.Length];
        return sent == frame && frame != 0;
    }
}
