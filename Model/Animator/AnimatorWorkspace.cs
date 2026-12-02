namespace Xanadu.Model.Animator;

/// <summary>
/// The animator's four workspaces, one at a time: building the rig (the rest
/// pose, every clip moves with it), simplified framed pose-to-pose mode,
/// full timeline animating, or watching it with the editing panels gone.
/// </summary>
public enum AnimatorWorkspace
{
    Rig,
    Framed,
    Animate,
    Preview,
}
