using MoonWorks.Graphics;
using Xanadu.Slang;
using Buffer = MoonWorks.Graphics.Buffer;
using CompiledShader = Xanadu.Slang.CompiledShader;
using Texture = MoonWorks.Graphics.Texture;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// A stack's lists by address (and its graph images by bindless sampled/storage slot pair), as a stage that reaches
/// them through <see cref="ListReach"/> reads them: pushed at uniform <see cref="ListReach.Slot"/>.
/// </summary>
internal unsafe struct ListAddresses
{
    private fixed ulong _at[ListReach.MaxLists];

    // The last set asked for. A stack's passes come one after another on the same buffers/images, and asking the device
    // layer for each of them again cost more than the rest of recording the pass.
    private static readonly Buffer?[] AskedBuffers = new Buffer?[ListReach.MaxLists];
    private static readonly Texture?[] AskedImages = new Texture?[ListReach.MaxLists];
    private static ListAddresses _last;
    private static int _askedBuffers = -1;
    private static int _askedImages = -1;

    /// <summary>At the start of a frame: SDL may have moved a buffer or pooled texture since the last one, so ask again.</summary>
    public static void Forget()
    {
        _askedBuffers = -1;
        _askedImages = -1;
    }

    /// <summary>The bytes of the block a stage declares for the lists and images last asked for: what is pushed, not all 2 KB.</summary>
    private static int Bytes => ListReach.BlockBytes(Math.Max(0, _askedBuffers) + Math.Max(0, _askedImages));

    private static ListAddresses Of(Buffer[]? buffers, Texture?[]? images)
    {
        int bCount = Math.Min(buffers?.Length ?? 0, ListReach.MaxLists);
        int iCount = Math.Min(images?.Length ?? 0, ListReach.MaxLists - bCount);
        bool same = bCount == _askedBuffers && iCount == _askedImages;
        for (int k = 0; same && k < bCount; k++)
            same = ReferenceEquals(AskedBuffers[k], buffers![k]);
        for (int k = 0; same && k < iCount; k++)
            same = ReferenceEquals(AskedImages[k], images![k]);
        if (same)
            return _last;

        var addresses = new ListAddresses();
        for (int k = 0; k < bCount; k++)
            addresses._at[k] = DeviceLayer.Address(AskedBuffers[k] = buffers![k]);
        for (int k = 0; k < iCount; k++)
        {
            Texture? tex = AskedImages[k] = images![k];
            if (tex is not null)
            {
                uint sampled = DeviceLayer.BindlessSampled(tex);
                uint storage = DeviceLayer.BindlessStorage(tex);
                addresses._at[bCount + k] = sampled | ((ulong)storage << 32);
            }
        }
        _askedBuffers = bCount;
        _askedImages = iCount;
        return _last = addresses;
    }

    /// <summary>Pushes the lists' addresses and graph image bindless handles for a compute stage that reaches them.</summary>
    public static void Compute(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers, Texture?[]? images = null)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers, images);
            commands.PushComputeUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }

    /// <summary>Pushes the lists' addresses and graph image bindless handles for a vertex/mesh stage that reaches them.</summary>
    public static void Vertex(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers, Texture?[]? images = null)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers, images);
            commands.PushVertexUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }

    /// <summary>Pushes the lists' addresses and graph image bindless handles for a fragment stage that reaches them.</summary>
    public static void Fragment(CommandBuffer commands, CompiledShader stage, Buffer[]? buffers, Texture?[]? images = null)
    {
        if (stage.Reached)
        {
            ListAddresses at = Of(buffers, images);
            commands.PushFragmentUniformData(&at, (uint)Bytes, ListReach.Slot);
        }
    }
}
