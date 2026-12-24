using System;
using System.Collections.Generic;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;

namespace Xanadu.Bench;

/// <summary>A scene store in memory for the bench's scene probe: saves stay off disk and loads read what was saved or generated.</summary>
internal sealed class MemorySceneStore : ISceneStore
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public bool Exists(string name) => _files.ContainsKey(name);

    public byte[]? Read(string name) => _files.TryGetValue(name, out byte[]? bytes) ? bytes : null;

    public string? Write(string name, byte[] bytes)
    {
        _files[name] = bytes;
        return null;
    }

    public string? Delete(string name)
    {
        _files.Remove(name);
        return null;
    }

    public DateTime? Written(string name) => _files.ContainsKey(name) ? DateTime.UnixEpoch : null;

    public void Put(string name, byte[] bytes) => _files[name] = bytes;
}

/// <summary>The 100,000-entity scene the load probe loads (one <c>Small { uint v; }</c> component an entity).</summary>
internal static class SceneBenchFile
{
    public const string Name = "bench/scene";
    public const int Entities = 100_000;

    public static byte[] Build()
    {
        List<SceneEntity> entities = new(Entities);
        for (uint i = 0u; i < Entities; i++)
            entities.Add(new SceneEntity(0u, 0u, [new SceneComponentData("Small", [new SceneFieldData("v", "uint", [i % 1000u])])], [], []));
        return SceneBinary.Write(new SceneDocument(1u, entities));
    }
}
