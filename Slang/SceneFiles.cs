namespace Xanadu.Slang;

/// <summary>
/// Scene files (<c>.xscene</c>): <c>Assets/Scenes/&lt;name&gt;.xscene</c> in the game folder, apart from shader sources so
/// saving a scene never reads as a code change. A name is a path under that folder (<c>learn/scene</c>), never out of it.
/// Storage provides the store (<c>GameFiles.Install</c>); nothing else touches those files.
/// </summary>
public interface ISceneStore
{
    /// <summary>Whether a scene file exists under <paramref name="name"/>.</summary>
    bool Exists(string name);

    /// <summary>The file's bytes; null when there is no such scene.</summary>
    byte[]? Read(string name);

    /// <summary>Writes <paramref name="bytes"/> under <paramref name="name"/>; null, or why the disk refused.</summary>
    string? Write(string name, byte[] bytes);
}

/// <summary>Where scene files are read and written: the store installed at start-up, or none.</summary>
public static class Scenes
{
    public static ISceneStore? Store { get; private set; }

    public static void Use(ISceneStore? store) => Store = store;
}
