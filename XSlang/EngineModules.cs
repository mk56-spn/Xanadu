namespace XSlang;

/// <summary>Which code is the engine's: the modules of the library's folders. Everything else is a game's.</summary>
public static class EngineModules
{
    /// <summary>Whether a module (<c>engine.rich.layout</c>) or a folder of the shaders' (<c>engine/rich</c>) is one of the library's.</summary>
    public static bool Has(string? name) => name?.Split('.', '/')[0] is "engine" or "ui" or "render";
}
