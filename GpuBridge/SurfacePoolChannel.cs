namespace Xanadu.GpuBridge;

/// <summary>How a <see cref="SurfaceImage"/>'s texels are laid out: what a <c>pool Surface</c>'s <c>format</c> can be.</summary>
public enum SurfaceTexels { Rgba8, Rgba16F, Rgba32F, Rg16F, R32F }

/// <summary>
/// One image of a <c>pool Surface</c> as a frame left it (<see cref="IGpuBridge.TakeSurface"/>): its texels row by row in
/// the pool's own format, <see cref="Width"/> by <see cref="Height"/>; smaller than the surface's
/// <see cref="FullWidth"/> by <see cref="FullHeight"/> when that is more than <see cref="MostWidth"/> by <see cref="MostHeight"/>.
/// </summary>
public sealed record SurfaceImage(string Pool, int Index, int Width, int Height, int FullWidth, int FullHeight, SurfaceTexels Format, byte[] Texels)
{
    public const int MostWidth = 1280, MostHeight = 720;
}

/// <summary>The <c>pool Surface</c> half of <see cref="GpuBridgeChannel"/>: the images asked back, each handed over once.</summary>
internal sealed class SurfacePoolChannel
{
    private readonly List<(string Pool, int Index)> _asked = [];
    private readonly List<(string Pool, int Index)> _askedTaken = [];
    private readonly Dictionary<string, SurfaceImage> _answers = new(StringComparer.Ordinal);

    public void Ask(string pool, int index)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pool);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (!_asked.Contains((pool, index)))
            _asked.Add((pool, index));
    }

    public SurfaceImage? Take(string pool) => _answers.Remove(pool, out SurfaceImage? image) ? image : null;

    public IReadOnlyList<(string Pool, int Index)> TakeAsked()
    {
        _askedTaken.Clear();
        _askedTaken.AddRange(_asked);
        _asked.Clear();
        return _askedTaken;
    }

    public void Publish(SurfaceImage image) => _answers[image.Pool] = image;
}
