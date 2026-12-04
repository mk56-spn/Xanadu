using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Core.Keys;
using Xanadu.Core.Timeline;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// A drawer's rig poses on the GPU (sample.slang): every rig drawn this frame gets its rest pose and its pose program
/// (<see cref="RigPlay"/>), with any pose it is given; the clips its steps sample keep their transform channels and
/// keys on the GPU while they live. A clip edited in place is dropped with <see cref="Forget"/>.
/// </summary>
internal sealed class XifRigPoses
{
    private const uint NoClip = uint.MaxValue;

    private readonly List<GpuPoseChannel> _channels = [];
    private readonly List<GpuPoseKey> _keys = [];
    private readonly List<GpuPoseClip> _clips = [];
    private readonly List<GpuPoseOp> _ops = [];
    private readonly List<uint> _choices = [];
    private readonly List<GpuRigJoint> _givenJoints = [], _givenParts = [], _restJoints = [], _restParts = [];
    private ConditionalWeakTable<RigClip, Kept> _kept = [];
    private bool _clipsChanged = true;

    public void Clear()
    {
        _ops.Clear();
        _choices.Clear();
        _givenJoints.Clear();
        _givenParts.Clear();
        _restJoints.Clear();
        _restParts.Clear();
    }

    /// <summary>Drops every clip kept, after one was edited in place.</summary>
    public void Forget()
    {
        _kept = [];
        _channels.Clear();
        _keys.Clear();
        _clips.Clear();
        _clipsChanged = true;
    }

    /// <summary>A rig of <paramref name="package"/> drawn as <paramref name="play"/>: its rest pose, and its program's steps.</summary>
    public (uint First, uint Count) Add(RigPackage package, RigPlay play)
    {
        foreach (RigBone bone in package.Skeleton.Bones)
            _restJoints.Add(GpuRigJoint.Of(RigTransform.From(bone.Rest)));
        foreach (RigAttachment part in package.Attachments)
            _restParts.Add(GpuRigJoint.Of(RigTransform.From(part.Transform)));

        int first = _ops.Count;
        foreach (RigPlayStep step in play.Steps)
        {
            _ops.Add(new GpuPoseOp
            {
                From = (uint)step.From, Mix = (uint)step.Mix, Clip = step.Clip is { } clip ? ClipOf(package, clip) : NoClip,
                FirstChoice = (uint)_choices.Count, Time = step.Clip?.Wrap(step.Time) ?? 0f, Weight = step.Weight,
                GivenJoint = (uint)_givenJoints.Count, GivenPart = (uint)_givenParts.Count,
            });
            for (int p = 0; p < package.Attachments.Count; p++)
                _choices.Add(step.Choices is { } choices && p < choices.Length ? choices[p] : RigPlayStep.Mixed);
            if (step.From == RigPlayFrom.Given && step.Pose is { } given)
                Give(package, given);
        }
        return ((uint)first, (uint)(_ops.Count - first));
    }

    /// <summary>A given pose's joints and parts; a part it doesn't have sits as authored.</summary>
    private void Give(RigPackage package, RigPose pose)
    {
        for (int b = 0; b < package.Skeleton.Bones.Count; b++)
            _givenJoints.Add(GpuRigJoint.Of(b < pose.Bones.Length ? pose.Bones[b] : RigTransform.Identity));
        for (int p = 0; p < package.Attachments.Count; p++)
        {
            _givenParts.Add(GpuRigJoint.Of(p < pose.Attachments.Length ? pose.Attachments[p]
                : RigTransform.From(package.Attachments[p].Transform)));
        }
    }

    /// <summary>Where a clip's transform channels sit: what RigSampler writes into a pose's transforms.</summary>
    private uint ClipOf(RigPackage package, RigClip clip)
    {
        if (_kept.TryGetValue(clip, out Kept? kept) && ReferenceEquals(kept.Package, package))
            return kept.Index;
        var bones = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < package.Skeleton.Bones.Count; i++)
            bones[package.Skeleton.Bones[i].Id] = i;
        var parts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < package.Attachments.Count; i++)
            parts[package.Attachments[i].Id] = i;

        int firstChannel = _channels.Count;
        foreach (KeyChannel channel in clip.Channels)
        {
            if (!channel.IsRigField || ValueOf(channel.Property) is not { } property)
                continue;
            bool bone = channel.Target == RigChannelTarget.Bone;
            if (!(bone ? bones : parts).TryGetValue(channel.TargetId, out int index))
                continue;
            // Bones keep their rest length unless explicitly movable.
            if (bone && RigSampler.IsTranslation(channel.Property) && !package.Skeleton.Bones[index].CanTranslate)
                continue;
            _channels.Add(new GpuPoseChannel(bone ? 0u : 1u, (uint)index, property, (uint)_keys.Count, (uint)channel.Keys.Count));
            foreach (Keyframe key in channel.Keys)
                _keys.Add(new GpuPoseKey(key.Time, key.Value, EaseOf(key.Ease), key.TangentOut, key.TangentIn));
        }
        _clips.Add(new GpuPoseClip((uint)firstChannel, (uint)(_channels.Count - firstChannel), 0, 0));
        _kept.AddOrUpdate(clip, kept = new Kept(package, (uint)_clips.Count - 1));
        _clipsChanged = true;
        return kept.Index;
    }

    /// <summary>A transform property as sample.slang numbers it; null for what isn't a transform.</summary>
    private static uint? ValueOf(RigChannelProperty property) => property switch
    {
        RigChannelProperty.TranslationX => 0,
        RigChannelProperty.TranslationY => 1,
        RigChannelProperty.Rotation => 2,
        RigChannelProperty.ScaleX => 3,
        RigChannelProperty.ScaleY => 4,
        RigChannelProperty.Depth => 5,
        _ => null,
    };

    /// <summary>A key's ease as sample.slang numbers it: held, linear, by its slopes, or a named curve.</summary>
    private static uint EaseOf(KeyEase ease) => ease switch
    {
        KeyEase.Step => 0,
        KeyEase.Linear => 1,
        KeyEase.CubicBezier => 2,
        _ => KeyEases.Shape(ease) is var (family, direction) ? 3 + (uint)family * 4 + (uint)direction : 1,
    };

    public void Send(CanvasMaterial material, int joints, int parts)
    {
        HostLists lists = material.Lists;
        if (_clipsChanged)
        {
            XifRigCorners.Send(lists, "poseChannels", _channels);
            XifRigCorners.Send(lists, "poseKeys", _keys);
            XifRigCorners.Send(lists, "poseClips", _clips);
            _clipsChanged = false;
        }
        XifRigCorners.Send(lists, "poseOps", _ops);
        XifRigCorners.Send(lists, "poseChoices", _choices);
        XifRigCorners.Send(lists, "givenJoints", _givenJoints);
        XifRigCorners.Send(lists, "givenParts", _givenParts);
        XifRigCorners.Send(lists, "restJoints", _restJoints);
        XifRigCorners.Send(lists, "restPartPoses", _restParts);
        foreach (string name in (ReadOnlySpan<string>)["joints", "incomingJoints"])
            lists.Size(name, Math.Max(1, joints));
        foreach (string name in (ReadOnlySpan<string>)["partPoses", "incomingParts"])
            lists.Size(name, Math.Max(1, parts));
    }

    private sealed record Kept(RigPackage Package, uint Index);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuPoseChannel(uint Part, uint Index, uint Property, uint FirstKey, uint Keys)
{
    private readonly uint _pad0, _pad1, _pad2;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuPoseKey(float Time, float Value, uint Ease, float SlopeOut, float SlopeIn)
{
    private readonly float _pad0, _pad1, _pad2;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuPoseClip(uint FirstChannel, uint Channels, uint Pad0, uint Pad1);

[StructLayout(LayoutKind.Sequential)]
internal struct GpuPoseOp
{
    public uint From, Mix, Clip, FirstChoice;
    public float Time, Weight;
    public uint GivenJoint, GivenPart;
}
