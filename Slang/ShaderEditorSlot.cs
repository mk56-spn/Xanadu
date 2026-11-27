using Friflo.Engine.ECS;

namespace Xanadu.Slang;

/// <summary>
/// On a UI node: a place for the shader editor, the same one the shader tool
/// has (code, problems, completion, preview), for UI that can't build it itself
/// (the docs). The host hears the tag land and fills the node once it is told
/// what to edit (<see cref="EditShaderStack"/>).
/// </summary>
public struct ShaderEditorSlot : ITag;

/// <summary>
/// Emitted on a <see cref="ShaderEditorSlot"/>: edit this stack's files (its path in the
/// game folder) there, fresh from disk, dropping any edits made in it. Nothing is saved.
/// </summary>
public readonly record struct EditShaderStack(string Path);
