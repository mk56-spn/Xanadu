namespace Xanadu.Spine;

/// <summary>
/// The Spine's font strip as uploaded (<c>Systems/engine/text.xs</c>): RGBA rows, white with each character's distance
/// field in alpha. A world sends it as <see cref="Texture"/> on its bridge and puts its bindless index in
/// <see cref="Scalar"/>.
/// </summary>
public sealed record SpineFontStrip(byte[] Rgba, int Width, int Height)
{
    /// <summary>The strip's texture name on the bridge, and the scalar its bindless index goes in.</summary>
    public const string Texture = "engine.text.font", Scalar = "textFont";
}
