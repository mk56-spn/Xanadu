namespace XSlang.Compiler;

/// <summary>
/// The built-in component a Doll 1 system writes an entity's geometry into: its primitives, as rows in the frame
/// arena (<c>add DynamicMesh(slice) to e;</c>). A corner system draws them, an instance a primitive, and a fragment
/// reads its own back with <c>mesh.at&lt;T&gt;(px.primId)</c>. Joins a program's components when anything uses it.
/// </summary>
public static class DynamicMesh
{
    public const string Name = "DynamicMesh";

    private const string Body = """
            uint64_t base;
            uint count;
            uint pad;
            T at<T>(uint i) { return ((T*)base)[i]; }
        """;

    /// <summary>Shared code after the components: <c>DynamicMesh(slice)</c>, over any row type, and <c>DynamicMesh(n)</c>, n primitives with no rows.</summary>
    public const string Helpers = """
        extension DynamicMesh {
            __init<T>(FrameSlice<T> slice) { base = slice.baseAddr; count = slice.count; pad = 0u; }
            __init(uint primitives) { base = 0ull; count = primitives; pad = 0u; }
        }
        """;

    public static SpineComponent Component { get; } = new(Name, IsPublic: true, Body, Line: 0, SourceLabel: "spine");
}
