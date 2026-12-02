using MoonWorks.Graphics;
using Xanadu.Slang;
using Buffer = MoonWorks.Graphics.Buffer;
using CompiledShader = Xanadu.Slang.CompiledShader;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// A stack's lists by address, as a stage that reaches them through pointers reads them (<see cref="ListReach"/>):
/// one ulong a list in <see cref="StackBuild.Buffers"/> order, pushed at uniform <see cref="ListReach.Slot"/>.
/// </summary>
internal unsafe struct ListAddresses
{
    private fixed ulong _at[ListReach.MaxLists];

    // The last set asked for. A stack's passes come one after another on the same buffers, and asking the device
    // layer for each of them again cost more than the rest of recording the pass.
    private static readonly Buffer?[] Asked = new Buffer?[ListReach.MaxLists];
    private static ListAddresses _last;
    private static int _asked = -1;

    /// <summary>At the start of a frame: SDL may have moved a buffer since the last one, so ask again.</summary>
    public static void Forget() => _asked = -1;

    /// <summary>The bytes of the block a stage declares for the lists last asked for: what is pushed, not all 2 KB.</summary>
    private static int Bytes => ListReach.BlockBytes(_asked);

    private static ListAddresses Of(Buffer[]? buffers)
    {
        int count = Math.Min(buffers?.Length ?? 0, ListReach.MaxLists);
        bool same = count == _asked;
        for (int k = 0; same && k < count; k++)
            same = ReferenceEquals(Asked[k], buffers![k]);
        if (same)
            return _last;

        var addresses = new ListAddresses();
        for (int k = 0; k < count; k++)
            addresses._at[k] = DeviceLayer.Address(Asked[k] = buffers![k]);
        _asked = count;
        return _last = addresses;
    }

    /// <summary>Pushes the lists' addresses for a compute stage that reaches them.</summary>
    public static void Compute(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers);
            commands.PushComputeUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }

    /// <summary>Pushes the lists' addresses for a vertex stage that reaches them.</summary>
    public static void Vertex(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers);
            commands.PushVertexUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }

    /// <summary>Pushes the lists' addresses for a fragment stage that reaches them.</summary>
    public static void Fragment(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers);
            commands.PushFragmentUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }
}
