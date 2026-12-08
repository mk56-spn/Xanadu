namespace Xanadu.Rendering.Spine;

/// <summary>The Spine's font strip as uploaded: RGBA rows, white with each character's distance field in alpha.</summary>
public sealed record SpineFontStrip(byte[] Rgba, int Width, int Height);
