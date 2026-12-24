using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;

namespace Xanadu.Tools.Shaders;

/// <summary>What was set and the game doesn't say yet, by an entity's key and what of it: a drag would jump back without it.</summary>
internal sealed class DesignHeld
{
    private const long PatienceMs = 1000;
    private readonly Dictionary<(uint Key, string What), (uint[] Words, long Until)> _held = [];

    public void Hold(uint key, string what, params uint[] words) => _held[(key, what)] = (words, Environment.TickCount64 + PatienceMs);
    public void Clear() => _held.Clear();

    /// <summary>What was set, until <paramref name="says"/> is the same or it has been too long.</summary>
    public uint[] Or(uint key, string what, uint[] says)
    {
        if (!_held.TryGetValue((key, what), out (uint[] Words, long Until) held))
            return says;
        if (!held.Words.SequenceEqual(says) && Environment.TickCount64 < held.Until)
            return held.Words;
        _held.Remove((key, what));
        return says;
    }
}

/// <summary>A widget's components in the running game, with what was just set.</summary>
/// <param name="Within">Where it is in its parent, for a <c>Position</c> that leaves it there.</param>
internal sealed record DesignView(uint Key, SpinePicked Picked, SpinePlan Plan, DesignHeld Held, Vector2 Within)
{
    /// <summary>The component in the game's plan; null when the game has none like it.</summary>
    public SpineComponentSlot? SlotOf(DesignPart part) => Plan.Components.FirstOrDefault(c => DesignRow.Bare(c.Name) == part.Component && c.Module == part.Module);

    public SpineTagBit? TagOf(DesignTag tag) => Plan.Tags.FirstOrDefault(t => DesignRow.Bare(t.Name) == tag.Tag && t.Module == XSlang.Frames.SceneKits.Ui);

    public bool Has(DesignPart part) => SlotOf(part) is { } slot && On(slot.Name, Picked.Components.Any(c => c.Name == slot.Name));
    public bool Has(DesignTag tag) => TagOf(tag) is { } slot && On(slot.Name, Picked.Tags.Contains(slot.Name));

    /// <summary>Whether it is made from a prefab of that name.</summary>
    public bool IsA(string prefab) => Picked.Prefabs.Any(p => DesignRow.Bare(p) == prefab);

    /// <summary>A field's numbers; what it is without being set while the game has none.</summary>
    public float[] ValueOf(DesignPart part, DesignField field)
    {
        if (SlotOf(part) is not { } slot || !slot.Fields.TryGetValue(field.Name, out SpineFieldSlot at))
            return field.Default;
        uint[] words = Held.Or(Key, $"{slot.Name}.{field.Name}", WordsOf(slot, field.Name));
        return words.Length == 0 ? field.Default
            : field.Halves ? [(float)BitConverter.UInt16BitsToHalf((ushort)words[0]), (float)BitConverter.UInt16BitsToHalf((ushort)(words[0] >> 16))]
            : [.. words.Select(w => !at.Whole ? BitConverter.UInt32BitsToSingle(w) : at.Signed ? (int)w : w)];
    }

    /// <summary>The line of text, as it was last set.</summary>
    public string Text
    {
        get
        {
            if (SlotOf(DesignFields.Text) is not { } slot)
                return "";
            uint[] count = Held.Or(Key, slot.Name + ".count", WordsOf(slot, "count")), chars = Held.Or(Key, slot.Name + ".chars", WordsOf(slot, "chars"));
            return count.Length == 0 ? "" : IdePropsLink.Unpacked(chars, (int)Math.Min(count[0], IdePropsLink.TextChars));
        }
    }

    /// <summary>The edit of the game that sets a field, which is held until the game says so.</summary>
    public DesignRowEdit Set(DesignPart part, DesignField field, float[] value)
    {
        SpineComponentSlot slot = SlotOf(part)!;
        SpineFieldSlot at = slot.Fields[field.Name];
        uint[] words = field.Halves ? [BitConverter.HalfToUInt16Bits((Half)value[0]) | (uint)BitConverter.HalfToUInt16Bits((Half)value[1]) << 16]
            : [.. value.Select(v => !at.Whole ? BitConverter.SingleToUInt32Bits(v) : at.Signed ? (uint)(int)MathF.Round(v) : (uint)MathF.Max(MathF.Round(v), 0))];
        Held.Hold(Key, $"{slot.Name}.{field.Name}", words);
        return new(SpineEdit.SetWords(0, slot.Name, field.Name, words), Key);
    }

    /// <summary>The edits that set the characters: four words at a time, those that change.</summary>
    public IEnumerable<DesignRowEdit> SetText(string text)
    {
        SpineComponentSlot slot = SlotOf(DesignFields.Text)!;
        uint[] was = IdePropsLink.Packed(Text, IdePropsLink.TextChars / 4), words = IdePropsLink.Packed(text, was.Length);
        uint count = (uint)Math.Min(text.Length, IdePropsLink.TextChars);
        Held.Hold(Key, slot.Name + ".chars", words);
        Held.Hold(Key, slot.Name + ".count", count);
        for (int i = 0; i < words.Length; i += 4)
            if (!was.AsSpan(i, 4).SequenceEqual(words.AsSpan(i, 4)))
                yield return new(SpineEdit.SetWords(0, slot.Name, $"chars[{i / 4}]", words.AsSpan(i, 4)), Key);
        yield return new(SpineEdit.SetWords(0, slot.Name, "count", [count]), Key);
    }

    public DesignRowEdit Put(DesignPart part, bool on)
    {
        Held.Hold(Key, SlotOf(part)!.Name, on ? 1u : 0u);
        return new(SpineEdit.Component(0, SlotOf(part)!.Name, on), Key);
    }

    public DesignRowEdit Put(DesignTag tag, bool on)
    {
        Held.Hold(Key, TagOf(tag)!.Name, on ? 1u : 0u);
        return new(SpineEdit.Tag(0, TagOf(tag)!.Name, on), Key);
    }

    private bool On(string name, bool says) => Held.Or(Key, name, [says ? 1u : 0u])[0] != 0;

    private uint[] WordsOf(SpineComponentSlot slot, string field) =>
        Picked.Components.FirstOrDefault(c => c.Name == slot.Name).Fields?.FirstOrDefault(f => f.Name == field)?.Words ?? [];
}
