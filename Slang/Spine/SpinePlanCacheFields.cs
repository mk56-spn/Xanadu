using System;
using System.Collections.Generic;
using System.IO;

namespace Xanadu.Slang.Spine;

/// <summary>Plan-cache serialisation of a row's fields by name (<see cref="SpineFieldSlot"/>): components', events', relations', lists' and pools'.</summary>
internal static class SpinePlanCacheFields
{
    public static void Write(BinaryWriter w, IReadOnlyDictionary<string, SpineFieldSlot> fields)
    {
        w.Write(fields.Count);
        foreach ((string name, SpineFieldSlot f) in fields)
        {
            w.Write(name); w.Write(f.Offset); w.Write(f.Size); w.Write(f.Whole); w.Write(f.Signed);
        }
    }

    public static Dictionary<string, SpineFieldSlot> Read(BinaryReader r)
    {
        int count = r.ReadInt32();
        var fields = new Dictionary<string, SpineFieldSlot>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
            fields[r.ReadString()] = new SpineFieldSlot(r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean());
        return fields;
    }
}
