using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Tests.Spine;

/// <summary>An inspected field's edit keeps its real type: floats stay floats, whole numbers round to their signed or unsigned range.</summary>
[TestFixture]
public sealed class SpineValueTests
{
    private static SpineValue Value()
    {
        var fields = new Dictionary<string, SpineFieldSlot>
        {
            ["f"] = new(0, 4),
            ["v"] = new(4, 8),
            ["i"] = new(12, 4, Whole: true, Signed: true),
            ["u"] = new(16, 4, Whole: true),
            ["b"] = new(20, 4, Whole: true, Signed: true),
        };
        return new SpineValue(new SpineComponentSlot("Probe", 0, 32, fields, null));
    }

    private static uint Word(SpineValue value, int at) =>
        MemoryMarshal.Read<uint>(value.Bytes.AsSpan(at, 4));

    [Test]
    public void AfloatStaysItsBits()
    {
        SpineValue value = Value().SetChannels("f", new Vector4(1.5f));
        Assert.That(Word(value, 0), Is.EqualTo(BitConverter.SingleToUInt32Bits(1.5f)));
    }

    [Test]
    public void AWholeFieldRoundsExplicitly()
    {
        SpineValue value = Value().SetChannels("i", new Vector4(2.6f));
        Assert.That(unchecked((int)Word(value, 12)), Is.EqualTo(3));
        value.SetChannels("i", new Vector4(-2.6f));
        Assert.That(unchecked((int)Word(value, 12)), Is.EqualTo(-3));
    }

    [Test]
    public void AWholeFieldKeepsToItsRange()
    {
        SpineValue value = Value().SetChannels("u", new Vector4(4_000_000_000f));
        Assert.That(Word(value, 16), Is.EqualTo(4_000_000_000u));
        value.SetChannels("u", new Vector4(-4f));
        Assert.That(Word(value, 16), Is.EqualTo(0u));
        value.SetChannels("i", new Vector4(3e9f));
        Assert.That(unchecked((int)Word(value, 12)), Is.EqualTo(int.MaxValue));
        value.SetChannels("u", new Vector4(float.NaN));
        Assert.That(Word(value, 16), Is.EqualTo(0u));
    }

    [Test]
    public void ChannelsWriteOnlyTheirWordsAndSetTheMask()
    {
        SpineValue value = Value();
        value.SetChannels("v", new Vector4(1f, 2f, 3f, 4f));
        Assert.That(BitConverter.UInt32BitsToSingle(Word(value, 4)), Is.EqualTo(1f));
        Assert.That(BitConverter.UInt32BitsToSingle(Word(value, 8)), Is.EqualTo(2f));
        Assert.That(Word(value, 0), Is.EqualTo(0u), "the field before is untouched");
        Assert.That(value.Mask, Has.Length.EqualTo(1));
        Assert.That(value.Mask[0] & 0b110, Is.EqualTo(0b110), "words 1 and 2 are set");
    }
}
