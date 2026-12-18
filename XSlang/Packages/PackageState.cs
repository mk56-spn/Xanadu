namespace XSlang;

/// <summary>
/// The package model's data, held beside the analysis's ECS (not in it: the process's component type budget is full):
/// each file's module and package, each top-level declaration's readable and emitted names, and the spans of qualified
/// references (<c>alias.Name</c>, <c>module.path.Name</c>, or a string's derived <c>NameLength</c>).
/// </summary>
internal sealed class PackageState
{
    public sealed record FileInfo(string Package, string Module);

    public sealed record DeclInfo(string Name, string Package, string Module, string Emitted, string Kind, bool Exported);

    public Dictionary<int, FileInfo> Files { get; } = [];

    public Dictionary<int, DeclInfo> Decls { get; } = [];

    /// <summary>Word entity id → the text span it covers and the suffix after the emitted name (empty for a plain qualified name).</summary>
    public Dictionary<int, (int Start, int End, string Suffix)> Qualified { get; } = [];
}
