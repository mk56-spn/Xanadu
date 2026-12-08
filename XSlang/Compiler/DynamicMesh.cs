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

    /// <summary>What <c>DynamicMesh(slice)</c> lowers to: the component plain (no constructors, so <c>(DynamicMesh)0</c> still works).</summary>
    public const string Make = "_spineDynamicMesh";

    /// <summary>Shared code after the components: <see cref="Make"/>.</summary>
    public const string Helpers = """
        DynamicMesh _spineDynamicMesh<T>(FrameSlice<T> slice) { DynamicMesh m = (DynamicMesh)0; m.base = slice.baseAddr; m.count = slice.count; return m; }
        """;

    public static SpineComponent Component { get; } = new(Name, IsPublic: true, Body, Line: 0, SourceLabel: "spine");
}
