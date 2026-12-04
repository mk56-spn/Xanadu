namespace Xanadu.Model.Animation;

/// <summary>Where a bone runs, for a skin's points to be weighed against (weigh.slang on the GPU, heat weights here).</summary>
public static class RigSkinBones
{
    /// <summary>
    /// Where a bone runs, in the space of <paramref name="world"/>: from its
    /// joint to its first child's, or, with no child, to its
    /// <see cref="RigBone.Tip"/>; a bone with neither is a point.
    /// </summary>
    public static (Vector2 From, Vector2 To) Segment(RigPackage package, Transform2D[] world, int bone)
    {
        Vector2 from = world[bone].Origin;
        int child = package.Skeleton.Bones.FindIndex(candidate => candidate.Parent == bone);
        if (child >= 0 && child < world.Length)
            return (from, world[child].Origin);
        return (from, world[bone] * package.Skeleton.Bones[bone].Tip);
    }
}
