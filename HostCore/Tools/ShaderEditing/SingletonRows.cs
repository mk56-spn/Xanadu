using System;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// INSPECT's rows for the values of the singleton picked in the plan: a row a field, as the world last sent it, each one a
/// value HISTORY can be asked of; and for a singleton that is an entity of its own, the row that picks that entity.
/// </summary>
internal sealed class SingletonRows
{
    private SpineBufferSlot? _singleton;
    private string[] _fields = [];

    /// <summary>The name of field <paramref name="number"/> as a condition says it (<see cref="WatchedValue"/>); null when no row has that number.</summary>
    public string? FieldName(uint number) => _singleton is { } singleton && number < _fields.Length ? $"{singleton.Shown}.{_fields[number]}" : null;

    /// <summary>What INSPECT shows, by its RESOURCES name: read back while it is a singleton that DATA doesn't read already.</summary>
    public void Pick(SpinePreview? spine, string? name)
    {
        _singleton = name is null ? null : spine?.Plan?.Buffers.FirstOrDefault(b => b.Singleton && b.Shown == name);
        _fields = _singleton is { } singleton ? [.. singleton.Fields.Where(f => f.Value.Offset % 4 == 0 && f.Value.Size is > 0 and <= 16 && f.Value.Size % 4 == 0)
            .OrderBy(f => f.Value.Offset).Select(f => f.Key)] : [];
        spine?.Values.Watch(_singleton is null || spine.Data.Name == name ? null : name, spine.Plan);
    }

    public void Add(IdeRowsBuilder b, SpinePreview? spine)
    {
        if (_singleton is not { } singleton || spine is null)
            return;
        SpineDataRead read = spine.Data.Name == singleton.Shown ? spine.Data : spine.Values;
        ReadOnlySpan<uint> row = read.Name == singleton.Shown && read.Bytes is { } bytes && bytes.Length >= singleton.Stride
            ? System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes) : [];
        if (WatchedValue.IsEntity(singleton))
        {
            if (row.Length > 0)
                b.Add($"entity {row[0]}", -1, "entity", new IdeRowAct(IdeRowAct.Entity, row[0] + 1, 0, 0));
            return;
        }
        int top = b.Add("VALUES", -1, "values");
        for (int i = 0; i < _fields.Length; i++)
            b.Add($"{_fields[i]}: {(row.Length == 0 ? "" : WatchWords.Of(singleton.Fields[_fields[i]], row))}", top, _fields[i], new IdeRowAct(IdeRowAct.Value, (uint)i, 0, 0));
    }
}
