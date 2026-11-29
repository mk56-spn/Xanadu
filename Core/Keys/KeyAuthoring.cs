using Xanadu.Core.Timeline;

namespace Xanadu.Core.Keys;

/// <summary>Writing a clip in code.</summary>
public static class KeyAuthoring
{
    /// <summary>
    /// Keys one field of <paramref name="node"/> ("" is what the clip plays on), easing into each next key with
    /// <paramref name="ease"/>, and stretches the clip to the last key:
    /// <c>new KeyClip().Keyed("title", PoseFields.Y, EasePreset.CubicOut, (0f, -40f), (0.3f, 0f))</c>.
    /// </summary>
    public static KeyClip Keyed(
        this KeyClip clip, string node, string field, EasePreset ease, params ReadOnlySpan<(float Time, float Value)> keys)
    {
        var address = new KeyAddress(node, "", field);
        foreach ((float time, float value) in keys)
        {
            clip.SetKey(address, time, value);
            clip.Duration = Math.Max(clip.Duration, time);
        }

        KeyChannel channel = clip.Need(address);
        for (int i = 0; i < channel.Keys.Count; i++)
            KeyEasing.Apply(channel, i, ease);
        return clip;
    }
}
