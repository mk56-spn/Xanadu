using Friflo.Engine.ECS;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Model.Animator.Intents;
using Xanadu.Model.Levels;

namespace Xanadu.Logic.Animator.Commands;

/// <summary>
/// SHAPE and LOOK (shader swatch) commands for the Framed Mode simplified right panel.
/// </summary>
public static class AnimatorFramedPartCommands
{
    public static void Listen(Entity session)
    {
        session.On<StepPartSelection>((s, e) => StepPart(s, e.Delta));
        session.On<FramedAddPrimitive>((s, e) => AddPrimitive(s, e.Preset));
        session.On<FramedSetBridge>((s, e) => SetBridge(s, e.Kind));
        session.On<FramedToggleClipMask>((s, _) => ToggleClipMask(s));
        session.On<FramedApplySwatch>((s, e) => ApplySwatch(s, e.SwatchName));
        session.On<FramedToggleShaderFit>((s, _) => ToggleShaderFit(s));
        session.On<FramedClearShader>((s, _) => ClearShader(s));
    }

    public static void StepPart(Entity session, int delta)
    {
        RigPackage package = session.GetComponent<AnimatorDocument>().Package;
        if (package.Attachments.Count == 0)
            return;
        ref AnimatorSelection selection = ref session.GetComponent<AnimatorSelection>();
        int next = selection.Attachment < 0
            ? 0
            : (selection.Attachment + delta + package.Attachments.Count) % package.Attachments.Count;
        selection.SelectOnlyAttachment(next);
        selection.Chain = -1;
        AnimatorSession.SetStatus(session, $"PART: {package.Attachments[next].Id.ToUpperInvariant()}");
    }

    private static RigAttachment? SelectedPart(Entity session)
    {
        RigPackage package = session.GetComponent<AnimatorDocument>().Package;
        int index = session.GetComponent<AnimatorSelection>().Attachment;
        if (index < 0 || index >= package.Attachments.Count)
            index = package.Attachments.Count > 0 ? 0 : -1;
        if (index < 0)
            return null;
        session.GetComponent<AnimatorSelection>().Attachment = index;
        return package.Attachments[index];
    }

    public static void AddPrimitive(Entity session, XifCurvePreset preset)
    {
        if (SelectedPart(session) is not { } part)
        {
            AnimatorSession.SetStatus(session, "NO PART TO ADD SHAPE TO");
            return;
        }
        AnimatorHistoryCommands.Edit(session, () =>
        {
            XifCurveEditing.AddPreset(part.Node, preset);
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, $"ADDED {preset.ToString().ToUpperInvariant()} TO {part.Id.ToUpperInvariant()}");
    }

    public static void SetBridge(Entity session, RigBridgeKind? kind)
    {
        if (SelectedPart(session) is not { } part)
            return;
        RigPackage package = session.GetComponent<AnimatorDocument>().Package;
        AnimatorHistoryCommands.Edit(session, () =>
        {
            part.Node.Modules.RemoveAll(m => m is RigBridge);
            if (kind == RigBridgeKind.TorsoQuad)
            {
                Color fill = part.Node.Polygons.Count > 0 ? part.Node.Polygons[0].Fill : new Color("#4b5563");
                part.Node.Modules.Add(RigBridge.Torso(fill));
            }
            else if (kind == RigBridgeKind.LimbTube)
            {
                Color fill = part.Node.Polygons.Count > 0 ? part.Node.Polygons[0].Fill : new Color("#4b5563");
                int boneA = RigRig.FindBone(package, part.BoneId);
                if (boneA < 0)
                    boneA = 0;
                int boneB = package.Skeleton.Bones.FindIndex(b => b.Parent == boneA);
                string idA = boneA < package.Skeleton.Bones.Count ? package.Skeleton.Bones[boneA].Id : "";
                string idB = boneB >= 0 ? package.Skeleton.Bones[boneB].Id : idA;
                part.Node.Modules.Add(RigBridge.LimbTube(idA, idB, fill));
            }
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, kind is null
            ? $"BRIDGE CLEARED ON {part.Id.ToUpperInvariant()}"
            : $"BRIDGE {kind.Value.ToString().ToUpperInvariant()} ON {part.Id.ToUpperInvariant()}");
    }

    public static void ToggleClipMask(Entity session)
    {
        if (SelectedPart(session) is not { } part)
            return;
        bool enabled = false;
        AnimatorHistoryCommands.Edit(session, () =>
        {
            if (part.Node.Get<XifClipMask>() is { } mask)
            {
                mask.Enabled = !mask.Enabled;
                enabled = mask.Enabled;
            }
            else
            {
                part.Node.Modules.Add(new XifClipMask { Enabled = true });
                enabled = true;
            }
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, enabled ? $"CLIPPED {part.Id.ToUpperInvariant()} TO PARENT" : $"UNCLIPPED {part.Id.ToUpperInvariant()}");
    }

    public static void ApplySwatch(Entity session, string swatchName)
    {
        if (SelectedPart(session) is not { } part)
            return;
        XifShaderPreset? preset = null;
        foreach (XifShaderPreset candidate in XifShaderPresets.All)
        {
            if (candidate.Name == swatchName)
            {
                preset = candidate;
                break;
            }
        }
        if (preset is null)
            return;

        AnimatorHistoryCommands.Edit(session, () =>
        {
            preset.Apply(part.Node);
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, $"APPLIED {preset.Name} TO {part.Id.ToUpperInvariant()}");
    }

    public static void ToggleShaderFit(Entity session)
    {
        if (SelectedPart(session) is not { } part || part.Node.Get<XifShader>() is not { } shader)
            return;
        AnimatorHistoryCommands.Edit(session, () =>
        {
            shader.Fit = !shader.Fit;
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, shader.Fit ? "SHADER [FIT] ON" : "SHADER [FIT] OFF");
    }

    public static void ClearShader(Entity session)
    {
        if (SelectedPart(session) is not { } part)
            return;
        AnimatorHistoryCommands.Edit(session, () =>
        {
            part.Node.Modules.RemoveAll(m => m is XifShader);
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, $"CLEARED SHADER ON {part.Id.ToUpperInvariant()}");
    }
}
