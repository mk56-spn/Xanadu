using System;
using System.IO;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>Plan-cache serialisation of what a plan says about lines of its source: its watched sites and its warnings.</summary>
internal static class SpinePlanCacheMarks
{
    public static void Write(BinaryWriter w, uint[] words)
    {
        w.Write(words.Length);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(words));
    }

    public static uint[] ReadWords(BinaryReader r)
    {
        var words = new uint[r.ReadInt32()];
        r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()));
        return words;
    }

    public static void Write(BinaryWriter w, SpineSite site)
    {
        w.Write(site.Label);
        w.Write(site.Line);
    }

    public static SpineSite ReadSite(BinaryReader r) => new(r.ReadString(), r.ReadInt32());

    public static void Write(BinaryWriter w, XsError warning)
    {
        w.Write(warning.Label);
        w.Write(warning.Line);
        w.Write(warning.Problem);
    }

    public static XsError ReadWarning(BinaryReader r) => new(r.ReadString(), r.ReadInt32(), r.ReadString());
}
