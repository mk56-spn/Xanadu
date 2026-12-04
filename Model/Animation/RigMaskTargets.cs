using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Model.Animation;

/// <summary>Which part each <see cref="XifClipMask"/> clips to: the rig stack clips on the GPU to that part's triangles.</summary>
internal static class RigMaskTargets
{
    /// <summary>Returns the attachment indices that at least one enabled <see cref="XifClipMask"/> references, or null if none.</summary>
    public static HashSet<int>? FindMaskTargets(RigPackage package)
    {
        HashSet<int>? targets = null;
        for (int i = 0; i < package.Attachments.Count; i++)
        {
            if (package.Attachments[i].Node.Get<XifClipMask>() is not { Enabled: true } mask)
                continue;
            int target = ResolveMaskTarget(package, i, mask);
            if (target < 0)
                continue;
            targets ??= [];
            targets.Add(target);
        }
        return targets;
    }

    /// <summary>Resolves which attachment index <paramref name="mask"/> clips against, or -1.</summary>
    public static int ResolveMaskTarget(RigPackage package, int index, XifClipMask mask)
    {
        if (mask.MaskAttachmentId.Length > 0)
        {
            for (int i = 0; i < package.Attachments.Count; i++)
            {
                if (package.Attachments[i].Id == mask.MaskAttachmentId)
                    return i;
            }
            return -1;
        }
        return index < package.AttachmentParents.Count ? package.AttachmentParents[index] : -1;
    }
}
