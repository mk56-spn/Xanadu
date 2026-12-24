namespace XSlang.Frames;

/// <summary>
/// The components and tags the engine gives every program by name, with no <c>use</c>: what an entity draws into and when,
/// the rect it covers, and its geometry. The back end makes them (<c>DrawBounds</c>, <c>DynamicMesh</c>,
/// <c>SpineLinks</c>); this is their shape, for prefabs, commands and parameters to name.
/// </summary>
internal static class FrameEngine
{
    internal const string Source = """
        module spine;
        public component Target { Entity target; }
        public component Reads { Entity target; }
        public component MaterialRef { Entity target; }
        public component ThemeRef { Entity target; }
        public component DrawOrder { uint order; }
        public component DrawRect { float4 rect; float4 cut; }
        public component DrawTurn { uint turned; float2 move; float4 axes; float4 outside; }
        public component DynamicMesh { uint64_t base; uint count; }
        public tag FillsTarget;
        """;

    public static FrameModule Module { get; } = FrameProgram.Module(FrameParser.ParseFile("spine", Source, []));

    private static readonly Dictionary<string, FrameType> Types = Module.File.Items.Where(i => FrameTypes.Of(i) is not null)
        .Select(i => new FrameType(FrameTypes.Name(i, "")!, FrameTypes.Of(i)!.Value, Module.Name, i)).ToDictionary(t => t.Name, StringComparer.Ordinal);

    public static FrameType? Type(string name) => Types.GetValueOrDefault(name);
}
