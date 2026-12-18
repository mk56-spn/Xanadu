using System.Collections.Generic;
using System.IO;

namespace Xanadu.Slang.Spine;

/// <summary>Plan-cache serialisation of a plan's saved kinds and layouts and its module names (<see cref="SpineSavedLayout"/>).</summary>
internal static class SpinePlanCacheSaved
{
    public static void Write(BinaryWriter w, SpineSavedLayout saved)
    {
        WriteKinds(w, saved.Components);
        WriteKinds(w, saved.Tags);
        WriteKinds(w, saved.Relations);
        w.Write(saved.SceneId is not null);
        if (saved.SceneId is not null)
            WriteKinds(w, [saved.SceneId]);
    }

    public static SpineSavedLayout Read(BinaryReader r)
    {
        SpineSavedKind[] components = [.. ReadKinds(r)], tags = [.. ReadKinds(r)], relations = [.. ReadKinds(r)];
        SpineSavedKind? scene = r.ReadBoolean() ? ReadKinds(r)[0] : null;
        return new SpineSavedLayout(components, tags, relations, scene);
    }

    private static void WriteKinds(BinaryWriter w, IReadOnlyList<SpineSavedKind> kinds)
    {
        w.Write(kinds.Count);
        foreach (SpineSavedKind kind in kinds)
        {
            w.Write(kind.Name);
            w.Write(kind.Kind);
            w.Write(kind.Key is not null);
            if (kind.Key is not null)
                w.Write(kind.Key);
            w.Write(kind.KeyType is not null);
            if (kind.KeyType is not null)
                w.Write(kind.KeyType);
            w.Write(kind.Fields.Count);
            foreach (SpineSavedField f in kind.Fields)
            {
                w.Write(f.Name);
                w.Write(f.Type);
                w.Write(f.Offset);
                w.Write(f.Size);
            }
        }
    }

    private static List<SpineSavedKind> ReadKinds(BinaryReader r)
    {
        int n = r.ReadInt32();
        var kinds = new List<SpineSavedKind>(n);
        for (int i = 0; i < n; i++)
        {
            string name = r.ReadString();
            int kind = r.ReadInt32();
            string? key = r.ReadBoolean() ? r.ReadString() : null;
            string? keyType = r.ReadBoolean() ? r.ReadString() : null;
            int fc = r.ReadInt32();
            var fields = new List<SpineSavedField>(fc);
            for (int f = 0; f < fc; f++)
                fields.Add(new SpineSavedField(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32()));
            kinds.Add(new SpineSavedKind(name, kind, fields, key, keyType));
        }
        return kinds;
    }
}
