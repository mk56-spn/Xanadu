using System;
using System.IO;
using System.Numerics;
using Xanadu.Core.Storage;

namespace Xanadu.Serialisation.Spine;

/// <summary>
/// One world edit (<see cref="SpineEdit"/>) as bytes, the same in a tape file and a world file's tape (Docs/engine.md
/// step 4): its op, entity, target, kind and field by name, value, index, group and what a scene's entity needs. Reading refuses an op it doesn't
/// know with <see cref="InvalidDataException"/>.
/// </summary>
public static class SpineEditCodec
{
    public static void Write(BinaryWriter w, SpineEdit edit)
    {
        w.Write((uint)edit.Op);
        w.Write(edit.Entity);
        w.Write(edit.Target);
        w.Write(edit.Kind);
        w.Write(edit.Field);
        w.Write(edit.Value.X);
        w.Write(edit.Value.Y);
        w.Write(edit.Value.Z);
        w.Write(edit.Value.W);
        w.Write(edit.Index);
        w.Write(edit.Group);
        w.Write(edit.Before);
        w.Write(edit.Entry);
        w.Write(edit.Number);
        w.Write(edit.Shape);
        w.Write(edit.Bits);
    }

    public static SpineEdit Read(BinaryReader r)
    {
        uint op = r.ReadUInt32();
        if (!Enum.IsDefined((SpineEditOp)op))
            throw new InvalidDataException($"unknown world edit {op}");
        uint entity = r.ReadUInt32(), target = r.ReadUInt32();
        string kind = r.ReadString(), field = r.ReadString();
        var value = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        return new SpineEdit((SpineEditOp)op, entity, target, kind, field, value, r.ReadUInt32(), r.ReadUInt32())
        {
            Before = r.ReadUInt32(), Entry = r.ReadUInt32(), Number = r.ReadUInt32(), Shape = r.ReadUInt32(), Bits = r.ReadBoolean(),
        };
    }
}
