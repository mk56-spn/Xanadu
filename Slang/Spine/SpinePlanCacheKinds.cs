using System.IO;

namespace Xanadu.Slang.Spine;

/// <summary>Plan-cache serialisation of what an entity is given bare: tags and prefabs.</summary>
internal static class SpinePlanCacheKinds
{
    public static void WriteTag(BinaryWriter w, SpineTagBit t)
    {
        w.Write(t.Name);
        w.Write(t.Kind);
        WriteModule(w, t.Module);
    }

    public static SpineTagBit ReadTag(BinaryReader r) => new(r.ReadString(), r.ReadInt32(), ReadModule(r));

    public static void WritePrefab(BinaryWriter w, SpinePrefabSlot p)
    {
        w.Write(p.Name);
        w.Write(p.Number);
        w.Write(p.Span);
        WriteModule(w, p.Module);
    }

    public static SpinePrefabSlot ReadPrefab(BinaryReader r) => new(r.ReadString(), r.ReadInt32(), r.ReadInt32(), ReadModule(r));

    private static void WriteModule(BinaryWriter w, string? module)
    {
        w.Write(module is not null);
        if (module is not null)
            w.Write(module);
    }

    private static string? ReadModule(BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;
}
