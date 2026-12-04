namespace Xanadu.Model.Animation;

/// <summary>
/// What a rig is drawn as: its <see cref="Pose"/>, whose part states (art, layer, visibility, opacity) decide what
/// draws, and the <see cref="Steps"/> the rig stack works its local pose out by (Assets/Shaders/Engine/rig/sample.slang):
/// a pose given as it is, or clips sampled on the GPU and blended as <see cref="AnimatorRuntime"/> blends them.
/// </summary>
public sealed record RigPlay(RigPose Pose, RigPlayStep[] Steps)
{
    /// <summary>A pose as it is, such as the animator's, edited by hand.</summary>
    public static RigPlay Of(RigPose pose) => new(pose, [RigPlayStep.Given(pose)]);

    /// <summary>A clip at a time: the CPU samples only its part states, the GPU its transforms.</summary>
    public static RigPlay Of(RigPackage package, RigClip clip, float time) =>
        new(RigSampler.Sample(package, clip, time, statesOnly: true), [new(RigPlayFrom.Rest, RigPlayMix.Replace, clip, time, 1f)]);
}

/// <summary>Where a step's pose comes in from, before its clip is written over it.</summary>
public enum RigPlayFrom
{
    /// <summary>The step's <see cref="RigPlayStep.Pose"/>.</summary>
    Given,

    /// <summary>The rig at rest.</summary>
    Rest,

    /// <summary>No offsets at all, for a clip added on.</summary>
    None,

    /// <summary>The pose so far, for a clip laid over it.</summary>
    Pose,
}

/// <summary>How a step's pose goes into the pose so far.</summary>
public enum RigPlayMix
{
    Replace,
    Blend,
    Add,
}

/// <summary>
/// One step of a rig's pose: a pose from <see cref="From"/>, with <see cref="Clip"/> at <see cref="Time"/> written
/// over it, mixed in by <see cref="Mix"/> at <see cref="Weight"/>. <see cref="Choices"/> says per part when it
/// mixes otherwise (<see cref="Take"/>, <see cref="Keep"/>, <see cref="Rests"/>).
/// </summary>
public readonly record struct RigPlayStep(RigPlayFrom From, RigPlayMix Mix, RigClip? Clip, float Time, float Weight,
    RigPose? Pose = null, byte[]? Choices = null)
{
    /// <summary>A part's choice: mixed as the step says.</summary>
    public const byte Mixed = 0;

    /// <summary>A part's choice: the incoming place taken whole, as a part only one side shows.</summary>
    public const byte Take = 1;

    /// <summary>A part's choice: the pose's place kept.</summary>
    public const byte Keep = 2;

    /// <summary>ORed into a part's choice: from none it comes in at its rest, as one that starts hidden does.</summary>
    public const byte Rests = 4;

    public static RigPlayStep Given(RigPose pose) => new(RigPlayFrom.Given, RigPlayMix.Replace, null, 0f, 1f, pose);
}

/// <summary>Per part, how a step mixes in, as <see cref="RigBlend"/> decides it from the two poses' part states.</summary>
public static class RigPlayChoices
{
    /// <summary><see cref="RigBlend.Crossfade"/>: a part only one side shows sits where that side puts it.</summary>
    public static byte[] Crossfade(RigPose from, RigPose to)
    {
        var choices = new byte[from.AttachmentStates.Length];
        for (int i = 0; i < choices.Length && i < to.AttachmentStates.Length; i++)
        {
            bool shownA = from.AttachmentStates[i].Alpha > 0f, shownB = to.AttachmentStates[i].Alpha > 0f;
            choices[i] = shownA == shownB ? RigPlayStep.Mixed : shownB ? RigPlayStep.Take : RigPlayStep.Keep;
        }
        return choices;
    }

    /// <summary>
    /// <see cref="RigBlend.Add"/>: a part the layer shows over a base that hides it sits where the layer puts it; one
    /// that starts hidden comes in at its rest even from an additive layer (<see cref="RigSampler"/>).
    /// </summary>
    public static byte[] Add(RigPackage package, RigPose basePose, RigPose layer, float weight)
    {
        weight = Math.Clamp(weight, 0f, 1f);
        var choices = new byte[basePose.AttachmentStates.Length];
        for (int i = 0; i < choices.Length && i < layer.AttachmentStates.Length; i++)
        {
            float under = basePose.AttachmentStates[i].Alpha;
            byte take = layer.AttachmentStates[i].Alpha * weight > under && under <= 0f ? RigPlayStep.Take : RigPlayStep.Mixed;
            choices[i] = (byte)(take | (package.Attachments[i].Hidden ? RigPlayStep.Rests : 0));
        }
        return choices;
    }
}
