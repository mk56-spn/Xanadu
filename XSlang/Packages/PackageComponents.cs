using Friflo.Engine.ECS;

namespace XSlang;

// What the package layer reads and writes on the analysis's entities (Analysis Mode.Package).

/// <summary>On a file entity: its module (<c>game.swarm.hud</c>) and package (<c>game.swarm</c>); empty for a synthetic file.</summary>
public struct FilePackage(string package, string module) : IComponent
{
    public string Package = package;
    public string Module = module;
}

/// <summary>On a top-level declaration: its name as written, its package and module, its emitted Slang name, kind and visibility.</summary>
public struct PackageDecl(string name, string package, string module, string emitted, string kind, bool exported) : IComponent
{
    public string Name = name;
    public string Package = package;
    public string Module = module;
    public string Emitted = emitted;
    public string Kind = kind;
    public bool Exported = exported;
}

/// <summary>On a qualified reference's last word (<c>alias.Name</c> or <c>a.b.Name</c>): the whole span to replace in the text.</summary>
public struct QualifiedSpan(int start, int end) : IComponent
{
    public int Start = start;
    public int End = end;
}
