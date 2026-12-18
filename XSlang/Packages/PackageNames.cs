namespace XSlang;

/// <summary>A package declaration's readable name, its package and module: what the CPU and IDE show for the emitted name.</summary>
public sealed record PackageNameRef(string Name, string Package, string Module, string Kind);
