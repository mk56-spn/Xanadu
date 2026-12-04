using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>
/// Which bones a skin's points may follow. How much each follows them is a stored skin's own, or, for a grid, worked
/// out on the GPU from the rest pose (weigh.slang).
/// </summary>
public static class RigSkinWeights
{
    /// <summary>The bones a mesh's points may follow, as indices; its own bone comes first.</summary>
    public static List<int> Influences(RigPackage package, RigAttachment attachment)
    {
        var bones = new List<int>();
        int own = RigRig.FindBone(package, attachment.BoneId);
        if (own >= 0)
            bones.Add(own);

        if (attachment.Mesh is { Bones.Count: > 0 } mesh)
        {
            foreach (string id in mesh.Bones)
            {
                int bone = RigRig.FindBone(package, id);
                if (bone >= 0 && !bones.Contains(bone))
                    bones.Add(bone);
            }
            return bones;
        }

        for (int i = 0; i < package.Skeleton.Bones.Count; i++)
        {
            if (package.Skeleton.Bones[i].Parent == own && own >= 0)
                bones.Add(i);
        }
        return bones;
    }
}
