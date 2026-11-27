using Xanadu.Core.Theme;

namespace Xanadu.Tools.DevTools.Autopsy;

/// <summary>
/// The Autopsy's series colours: what tells tracks, methods and collections apart.
/// They are data, so they stay plain colours under every theme; the chrome around
/// them draws with theme roles.
/// </summary>
internal static class AutopsyColours
{
    /// <summary>A bar's segments in turn, wrapping round.</summary>
    public static readonly Color[] Segments =
    [
        Palette.InfoSoft, Palette.Violet, Palette.Pink, Palette.Lime, Palette.Warning, Palette.Cyan,
        Palette.Gold, Palette.Success, Palette.PrimarySoft, Palette.Danger,
    ];

    /// <summary>Time a group spent in itself, past its children.</summary>
    public static readonly Color Self = new(0.36f, 0.4f, 0.48f);

    public static readonly Color Idle = new(0.22f, 0.26f, 0.33f);

    /// <summary>A track with no segment of its own.</summary>
    public static readonly Color Unmarked = Palette.BorderSubtle;

    /// <summary>Ink on a segment.</summary>
    public static readonly Color OnSegment = new(0.05f, 0.07f, 0.12f);

    public static readonly Color Gpu = Palette.Cyan;
    public static readonly Color MeasureBar = Palette.InfoSoft;

    public static readonly Color Gen0 = Palette.Cyan, Gen1 = Palette.Warning, Gen2 = Palette.Danger;
    public static readonly Color Heap = Palette.Violet, Process = Palette.InfoSoft, GpuMemory = Palette.Lime;
    public static readonly Color Allocated = Palette.Pink;
}
