namespace Xanadu.Slang;

/// <summary>
/// Experiments: stacks under <see cref="Folder"/>. The game's start-up compile skips the folder, and the shader tool
/// gives their cards a still instead of a live thumbnail.
/// </summary>
public static class LabStacks
{
    public const string Folder = "Assets/Shaders/Lab/";

    /// <summary>Whether an effect's path (in the game folder, either slash) is in <see cref="Folder"/>.</summary>
    public static bool Holds(string path)
    {
        string slashed = path.Replace('\\', '/');
        return slashed.Contains("/" + Folder, StringComparison.Ordinal) || slashed.StartsWith(Folder, StringComparison.Ordinal);
    }
}
