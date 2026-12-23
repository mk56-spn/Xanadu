using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang;

/// <summary>The words a place takes that are no names: a look's blend modes, and what a <c>pool</c>'s declaration is written with.</summary>
internal static class FixedWords
{
    public static readonly string[] Pools = ["Buffer", "Surface"];
    private static readonly string[] Lives = ["one_frame", "multi_frame"];
    private static readonly string[] Switches = ["true", "false"];

    /// <summary>The modes of <c>[Blend(…)]</c>.</summary>
    public static string[] Blends => FrameLooks.Blends;

    /// <summary>The settings between a pool's braces: <c>type: Cell, rows: 64</c>.</summary>
    public static string[] Settings(string pool) => pool == "Surface" ? SpinePoolLowering.SurfaceKeys : SpinePoolLowering.BufferKeys;

    /// <summary>What a setting can be, when it is one of a few words.</summary>
    public static string[] Values(string setting) => setting switch
    {
        "format" => SpinePoolLowering.Formats,
        "life" => Lives,
        "size" => ["screen"],
        "history" or "cached" or "depthStencil" => Switches,
        _ => [],
    };
}
