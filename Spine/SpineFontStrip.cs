namespace Xanadu.Spine;

/// <summary>
/// The Spine's font strip as uploaded (<c>engine/text.xs</c>): each character's multi-channel
/// distance field in RGB, its plain one in alpha, and a last row of advances. A world sends it as <see cref="Texture"/> on its bridge and puts its bindless index in
/// <see cref="Scalar"/>.
/// </summary>
public sealed record SpineFontStrip(byte[] Rgba, int Width, int Height)
{
    /// <summary>The strip's texture name on the bridge, and the scalar its bindless index goes in.</summary>
    public const string Texture = "engine.text.font", Scalar = "textFont";

    /// <summary>
    /// The characters past ASCII the mono face has, in the strip's order: character code 127 and on
    /// (<c>engine/text.xs</c>' <c>TextCount</c> is 95 + their number).
    /// </summary>
    public const string Extras = "…—–·×÷°±→←↑↓▶◀└─│•§‘’“”≤≥≠²³µπéü";

    public const int ExtraCount = 32;

    /// <summary>A character's code in the mono face: ASCII its own, an extra's from 127, '?' for one the strip lacks.</summary>
    public static byte CodeOf(char character) => character is >= ' ' and <= '~' ? (byte)character
        : Extras.IndexOf(character) is >= 0 and int at ? (byte)(127 + at) : (byte)'?';
}
