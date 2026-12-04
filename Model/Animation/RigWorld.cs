namespace Xanadu.Model.Animation;

/// <summary>
/// A pose's bones and parts in rig space, worked out on the CPU only when something asks: the rig stack poses on the
/// GPU, so a draw needs them only for what it still draws itself. Given ones are used as they are.
/// </summary>
public sealed class RigWorld(RigPackage package, RigPose pose, Transform2D[]? bones = null, Transform2D[]? attachments = null)
{
    private Transform2D[]? _bones = bones;
    private Transform2D[]? _attachments = attachments;

    public Transform2D[] Bones => _bones ??= RigRig.WorldBones(package, pose);

    public Transform2D[] Attachments => _attachments ??= RigRig.WorldAttachments(package, pose, Bones);
}
