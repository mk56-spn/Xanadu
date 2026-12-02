using System.Collections.Generic;
using Xanadu.Core.Keys;
using Xanadu.Model.Animation;

namespace Xanadu.Model.Animator;

/// <summary>One discrete pose card extracted from a <see cref="RigClip"/>.</summary>
public readonly record struct PoseCard(int Index, float Time, float Duration, int HoldFrames);

/// <summary>
/// Pure Pose Strip model: maps between discrete Framed Mode pose cards (with
/// hold counts at 8 / 12 / 24 fps) and ordinary <see cref="RigClip"/> keyframes,
/// so Framed Mode never forks the clip format.
/// </summary>
public static class AnimatorPoseStrip
{
    public const float TimeTolerance = 0.004f;
    public const int DefaultFps = 12;
    public const int MinHold = 1;
    public const int MaxHold = 24;
    public static readonly int[] FpsOptions = [8, 12, 24];

    /// <summary>Next frame rate in the 8 → 12 → 24 → 8 cycle.</summary>
    public static int NextFps(int current)
    {
        for (int i = 0; i < FpsOptions.Length; i++)
        {
            if (FpsOptions[i] == current)
                return FpsOptions[(i + 1) % FpsOptions.Length];
        }
        return DefaultFps;
    }

    /// <summary>
    /// Extracts the ordered pose cards from <paramref name="clip"/>. Each distinct
    /// keyframe time becomes one card whose hold count is its span in frames at
    /// <paramref name="fps"/>. An empty clip yields one card at t = 0.
    /// </summary>
    public static List<PoseCard> ExtractCards(RigClip? clip, int fps = DefaultFps)
    {
        fps = Math.Max(1, fps);
        float frame = 1f / fps;
        if (clip is null)
            return [new PoseCard(0, 0f, frame, 1)];

        var times = new List<float>();
        foreach (KeyChannel channel in clip.Channels)
        {
            if (channel.Target is not (RigChannelTarget.Bone or RigChannelTarget.Attachment))
                continue;
            foreach (Keyframe key in channel.Keys)
                AddUniqueTime(times, Math.Max(0f, key.Time));
        }
        times.Sort();
        if (times.Count == 0)
        {
            int hold = Math.Clamp((int)MathF.Round(Math.Max(frame, clip.Duration) * fps), MinHold, MaxHold);
            return [new PoseCard(0, 0f, hold * frame, hold)];
        }

        var cards = new List<PoseCard>(times.Count);
        float total = Math.Max(clip.Duration, times[^1] + frame);
        for (int i = 0; i < times.Count; i++)
        {
            float start = times[i];
            float end = i + 1 < times.Count ? times[i + 1] : total;
            float span = Math.Max(frame, end - start);
            int hold = Math.Clamp((int)MathF.Round(span * fps), MinHold, MaxHold);
            cards.Add(new PoseCard(i, start, span, hold));
        }
        return cards;
    }

    /// <summary>Index of the pose card active at <paramref name="time"/>.</summary>
    public static int ActiveCardIndex(IReadOnlyList<PoseCard> cards, float time)
    {
        if (cards.Count == 0)
            return 0;
        int active = 0;
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i].Time <= time + TimeTolerance)
                active = i;
            else
                break;
        }
        return active;
    }

    /// <summary>
    /// Inserts a new pose card right after <paramref name="afterIndex"/>, copying
    /// <paramref name="pose"/> with stepped easing, shifting later cards forward,
    /// and updating <see cref="RigClip.Duration"/>. Returns the new card's start time.
    /// </summary>
    public static float InsertPoseAfter(
        RigPackage package,
        RigClip clip,
        RigPose pose,
        int afterIndex,
        int holdFrames = 2,
        int fps = DefaultFps)
    {
        fps = Math.Max(1, fps);
        holdFrames = Math.Clamp(holdFrames, MinHold, MaxHold);
        float frame = 1f / fps;
        float insertDuration = holdFrames * frame;

        List<PoseCard> cards = ExtractCards(clip, fps);
        bool hadKeys = HasAnyPoseKeys(clip);
        if (!hadKeys)
        {
            // Bake card 0 first so the initial pose is preserved before adding card 1.
            WritePoseAt(package, clip, pose, 0f, KeyEase.Step);
            cards = ExtractCards(clip, fps);
        }

        int clamped = Math.Clamp(afterIndex, 0, Math.Max(0, cards.Count - 1));
        PoseCard anchor = cards[clamped];
        float insertTime = anchor.Time + anchor.HoldFrames * frame;

        ShiftKeysFrom(clip, insertTime - TimeTolerance, insertDuration);
        WritePoseAt(package, clip, pose, insertTime, KeyEase.Step);
        clip.Duration = Math.Max(clip.Duration + insertDuration, insertTime + insertDuration);
        if (clip.Loop)
            clip.LoopEnd = clip.Duration;
        return insertTime;
    }

    /// <summary>
    /// Deletes pose card <paramref name="index"/> (when at least 2 cards exist)
    /// and shifts all subsequent cards earlier to close the gap. Returns the time
    /// to seek to after deletion, or null if deletion was refused.
    /// </summary>
    public static float? DeleteCard(RigClip clip, int index, int fps = DefaultFps)
    {
        fps = Math.Max(1, fps);
        List<PoseCard> cards = ExtractCards(clip, fps);
        if (cards.Count <= 1 || index < 0 || index >= cards.Count)
            return null;

        PoseCard removed = cards[index];
        float gap = removed.Duration;
        RemoveKeysAt(clip, removed.Time);
        ShiftKeysFrom(clip, removed.Time + TimeTolerance, -gap);
        // Ensure the first remaining card sits at t = 0 if card 0 was deleted.
        List<PoseCard> after = ExtractCards(clip, fps);
        if (after.Count > 0 && after[0].Time > TimeTolerance)
            ShiftKeysFrom(clip, 0f, -after[0].Time);
        NormalizeDuration(clip, fps);

        List<PoseCard> finalCards = ExtractCards(clip, fps);
        int next = Math.Clamp(index, 0, finalCards.Count - 1);
        return finalCards[next].Time;
    }

    /// <summary>
    /// Sets card <paramref name="index"/>'s hold count to <paramref name="newHold"/>
    /// frames, shifting all subsequent keys and adjusting <see cref="RigClip.Duration"/>.
    /// </summary>
    public static bool SetHold(RigClip clip, int index, int newHold, int fps = DefaultFps)
    {
        fps = Math.Max(1, fps);
        newHold = Math.Clamp(newHold, MinHold, MaxHold);
        List<PoseCard> cards = ExtractCards(clip, fps);
        if (index < 0 || index >= cards.Count)
            return false;

        PoseCard card = cards[index];
        float frame = 1f / fps;
        float desired = newHold * frame;
        float delta = desired - card.Duration;
        if (MathF.Abs(delta) < 1e-4f)
            return false;

        if (index + 1 < cards.Count)
            ShiftKeysFrom(clip, cards[index + 1].Time - TimeTolerance, delta);
        clip.Duration = Math.Max(frame, clip.Duration + delta);
        if (clip.Loop)
            clip.LoopEnd = clip.Duration;
        return true;
    }

    /// <summary>
    /// Moves pose card <paramref name="from"/> to index <paramref name="to"/>,
    /// preserving every card's sampled pose and hold count. Returns the moved
    /// card's new start time, or null if no move was needed.
    /// </summary>
    public static float? Reorder(RigPackage package, RigClip clip, int from, int to, int fps = DefaultFps)
    {
        fps = Math.Max(1, fps);
        List<PoseCard> cards = ExtractCards(clip, fps);
        if (cards.Count <= 1 || from < 0 || from >= cards.Count)
            return null;
        to = Math.Clamp(to, 0, cards.Count - 1);
        if (from == to)
            return null;

        // Snapshot each card's sampled pose + hold before rebuilding channels.
        var snapshots = new List<(RigPose Pose, int Hold)>(cards.Count);
        foreach (PoseCard card in cards)
            snapshots.Add((RigSampler.Sample(package, clip, card.Time), card.HoldFrames));

        var moved = snapshots[from];
        snapshots.RemoveAt(from);
        snapshots.Insert(to, moved);

        // Clear pose channels and rebuild them in the new card order.
        clip.Channels.RemoveAll(c => c.Target is RigChannelTarget.Bone or RigChannelTarget.Attachment);
        float frame = 1f / fps;
        float cursor = 0f;
        float movedTime = 0f;
        for (int i = 0; i < snapshots.Count; i++)
        {
            if (i == to)
                movedTime = cursor;
            WritePoseAt(package, clip, snapshots[i].Pose, cursor, KeyEase.Step);
            cursor += snapshots[i].Hold * frame;
        }
        clip.Duration = Math.Max(frame, cursor);
        if (clip.Loop)
            clip.LoopEnd = clip.Duration;
        return movedTime;
    }

    /// <summary>Writes all bone transforms (and attachment layer/visibility overrides) at <paramref name="time"/>.</summary>
    public static void WritePoseAt(RigPackage package, RigClip clip, RigPose pose, float time, KeyEase ease)
    {
        for (int i = 0; i < package.Skeleton.Bones.Count && i < pose.Bones.Length; i++)
            RigAuthoring.KeyBoneTransform(package, clip, i, time, pose.Bones[i]);

        for (int i = 0; i < package.Attachments.Count && i < pose.AttachmentStates.Length; i++)
        {
            RigAttachmentState state = pose.AttachmentStates[i];
            if (state.HasLayer)
            {
                RigAuthoring.SetChannel(clip, RigChannelTarget.Attachment, package.Attachments[i].Id,
                    RigChannelProperty.Layer, time, state.Layer, ease);
            }
        }

        if (ease == KeyEase.Step)
        {
            foreach (KeyChannel channel in clip.Channels)
            {
                foreach (Keyframe key in channel.Keys)
                {
                    if (MathF.Abs(key.Time - time) <= TimeTolerance)
                        key.Ease = KeyEase.Step;
                }
            }
        }
    }

    private static bool HasAnyPoseKeys(RigClip clip)
    {
        foreach (KeyChannel channel in clip.Channels)
        {
            if (channel.Target is RigChannelTarget.Bone or RigChannelTarget.Attachment && channel.Keys.Count > 0)
                return true;
        }
        return false;
    }

    private static void AddUniqueTime(List<float> times, float time)
    {
        foreach (float existing in times)
        {
            if (MathF.Abs(existing - time) <= TimeTolerance)
                return;
        }
        times.Add(time);
    }

    private static void ShiftKeysFrom(RigClip clip, float fromTime, float delta)
    {
        foreach (KeyChannel channel in clip.Channels)
        {
            foreach (Keyframe key in channel.Keys)
            {
                if (key.Time >= fromTime)
                    key.Time = Math.Max(0f, key.Time + delta);
            }
            channel.Keys.Sort(static (a, b) => a.Time.CompareTo(b.Time));
        }
    }

    private static void RemoveKeysAt(RigClip clip, float time)
    {
        foreach (KeyChannel channel in clip.Channels)
            channel.Keys.RemoveAll(k => MathF.Abs(k.Time - time) <= TimeTolerance);
    }

    private static void NormalizeDuration(RigClip clip, int fps)
    {
        float frame = 1f / Math.Max(1, fps);
        float maxTime = 0f;
        foreach (KeyChannel channel in clip.Channels)
        {
            foreach (Keyframe key in channel.Keys)
                maxTime = Math.Max(maxTime, key.Time);
        }
        clip.Duration = Math.Max(frame, maxTime + 2f * frame);
        if (clip.Loop)
            clip.LoopEnd = clip.Duration;
    }
}
