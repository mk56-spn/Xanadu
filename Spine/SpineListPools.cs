using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// The buffers of a plan's system-local lists, at their BDA slots. A list with rows for every entity id
/// (<see cref="SpineListSlot.PerIds"/>) is made again, empty, when the world has room for more ids.
/// </summary>
internal sealed class SpineListPools : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly SpineUploads _uploads;
    private readonly SpineRetire _retire;
    private readonly Buffer[] _lists;

    public SpineListPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads, SpineRetire retire)
    {
        (_device, _plan, _uploads, _retire) = (device, plan, uploads, retire);
        _lists = new Buffer[plan.Lists.Count];
        for (int i = 0; i < _lists.Length; i++)
            _lists[i] = Create(plan.Lists[i], plan.World.Ids);
    }

    public Buffer this[int list] => _lists[list];

    /// <summary>Makes the lists with rows for every id as big as <paramref name="ids"/> are; each is worked out within a frame.</summary>
    public void Fit(int ids, SpineBuffers buffers)
    {
        for (int i = 0; i < _lists.Length; i++)
        {
            SpineListSlot slot = _plan.Lists[i];
            if (slot.Bytes(_plan.World.Ids, ids) <= _lists[i].Size)
                continue;
            _retire.Defer(_lists[i]);
            _lists[i] = Create(slot, ids);
            _uploads.Add(_lists[i], 0, new byte[_lists[i].Size]);
            buffers.Readable(slot.Name, (_lists[i], _lists[i].Size));
        }
    }

    /// <summary>Lets DATA ask each list back by its name.</summary>
    public void Readable(SpineBuffers buffers)
    {
        for (int i = 0; i < _lists.Length; i++)
            buffers.Readable(_plan.Lists[i].Name, (_lists[i], _lists[i].Size));
    }

    /// <summary>Each list at its plan slot in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        for (int i = 0; i < _lists.Length; i++)
            set(_plan.Lists[i].BdaSlot, _lists[i]);
    }

    private Buffer Create(SpineListSlot slot, int ids)
    {
        Buffer made = SpineAlloc.Buffer(_device, $"spine:list {slot.Name}", $"list {slot.Name}", slot.Bytes(_plan.World.Ids, ids), SpineGrow.StorageUsage);
        _uploads.Touch(made);
        return made;
    }

    public void Dispose()
    {
        foreach (Buffer list in _lists)
            list.Dispose();
    }
}
