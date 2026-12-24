using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A PNG of the session's preview is wanted (<see cref="ShotSystem"/>): at the square's size, or
/// <see cref="PreviewShot.LargeWidth"/> wide when <see cref="Large"/>; written to <see cref="Path"/>, or with none
/// into <c>user://shader-shots</c>.
/// </summary>
internal struct ShotRequested(bool large, string? path = null) : IComponent
{
    public bool Large = large;
    public string? Path = path;
}

/// <summary>The session's PNG under way, from the frame its picture was picked until it is written.</summary>
internal struct ShotTaken(PreviewShot shot) : IComponent
{
    public PreviewShot Shot = shot;
}

/// <summary>
/// The preview's <c>pool Buffer</c>s with a file are to be saved to their files, as the GPU holds them now
/// (<see cref="DataSaveSystem"/>).
/// </summary>
internal struct DataSaveRequested : ITag;

/// <summary>The preview runs the stack as last saved beside the edited one (<see cref="CompareSystem"/>).</summary>
internal struct CompareShown : ITag;

/// <summary>With <see cref="CompareShown"/>: the saved stack on the right of the divider, the edited one on the left.</summary>
internal struct CompareSwapped : ITag;

/// <summary>Which copy of a stack's files: as its folder holds them, as edited while they differ, or with scenes edited live written into them, which the editor's texts haven't yet.</summary>
internal enum FilesState
{
    Saved,
    Edited,
    Drafted,
}

/// <summary>
/// A stack's files in one <see cref="FilesState"/>; an entity holds one of each at most. On a session, the saved ones
/// are what a compare runs beside the edits (its owner sets them), and the drafted are its texts' own; on a shelved stack, its folder's and its edits'.
/// </summary>
internal struct StackFiles(FilesState state, List<StackFile> files) : IRelation<FilesState>
{
    public FilesState State = state;
    public List<StackFile> Files = files;

    public readonly FilesState GetRelationKey() => State;

    /// <summary>The <paramref name="state"/> files <paramref name="entity"/> holds, or null.</summary>
    public static List<StackFile>? Of(Entity entity, FilesState state) =>
        entity.TryGetRelation(state, out StackFiles files) ? files.Files : null;

    /// <summary>Drops the <paramref name="state"/> files, if it holds them.</summary>
    public static void Drop(Entity entity, FilesState state)
    {
        if (Of(entity, state) is not null)
            entity.RemoveRelation<StackFiles, FilesState>(state);
    }
}

/// <summary>The second preview a compare runs, while <see cref="CompareShown"/>.</summary>
internal struct ComparePreview(PreviewCompare value) : IComponent
{
    public PreviewCompare Value = value;
}
