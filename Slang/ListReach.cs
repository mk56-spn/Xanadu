using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A stack's lists reached through pointers instead of bindings (the device layer, Spine/Device/DeviceLayer.cs): every
/// list a stage declares is a property returning a <c>Ptr&lt;T&gt;</c> (xanadu.store's <c>List&lt;T&gt;</c> under
/// <see cref="Define"/>) from its address in one uniform block at <see cref="Slot"/>, so a stage binds none of them
/// and SDL_GPU's 8 storage buffers a pass stop counting lists. The host pushes every list's address in
/// <see cref="StackBuild.Buffers"/> order, as a ulong each. Always: the device layer is required.
/// </summary>
public static class ListReach
{
    /// <summary>The uniform slot the addresses take, in every stage's uniform set: the four a stage has, the last.</summary>
    public const int Slot = 3;

    /// <summary>
    /// The most lists a stack keeps (a build problem past it): the addresses' block is 2 KB at most, and a stack pushes only
    /// the part it declares (<see cref="BlockBytes"/>).
    /// </summary>
    public const int MaxLists = 256;

    /// <summary>The bytes of the addresses' block for <paramref name="lists"/> lists: a uint4 (two addresses) a line.</summary>
    public static int BlockBytes(int lists) => System.Math.Max(1, (lists + 1) / 2) * 16;

    /// <summary>The define that makes xanadu.store's List&lt;T&gt; a pointer.</summary>
    public const string Define = "XANADU_LIST_POINTERS=1";

    /// <summary>The addresses' block: one line, for the first declaration to carry.</summary>
    public static string Block(int lists, int set) =>
        $"struct XanaduLists {{ uint4 at[{BlockBytes(lists) / 16}]; }}; [[vk::binding({Slot}, {set})]] ConstantBuffer<XanaduLists> xanaduLists; ";

    /// <summary>List <paramref name="k"/> declared as its pointer, by its name.</summary>
    public static string Declared(string type, string name, int k) =>
        $"property List<{type}> {name} {{ get {{ return List<{type}>({At(k)}); }} }}";

    /// <summary>
    /// Slot <paramref name="k"/>'s 64 bits. One load of two words, and a cast: every reach of a list pastes it, so shifting
    /// two halves together was a third of a big program's code. Loaded as one 64-bit word it is shorter still, but
    /// NVIDIA's driver makes slower code of that: a program with many reaches in its loops ran 8% longer.
    /// </summary>
    public static string At(int k) => $"bit_cast<uint64_t>({Words(k)})";

    /// <summary>Slot <paramref name="k"/>'s two words, the low one first.</summary>
    private static string Words(int k) => $"xanaduLists.at[{k / 2}].{((k & 1) == 1 ? "zw" : "xy")}";

    /// <summary>Graph image bindless <c>TextureHandle</c> at slot <paramref name="slot"/> (after the stack's buffers): x = sampled, y = storage.</summary>
    public static string ImageHandle(int slot, bool storage) =>
        $"xanaduBindlessHandle({Words(slot)}.{(storage ? "y" : "x")})";

    /// <summary>Rewrites <c>bindlessSampled(img)</c> and <c>bindlessStorage(img)</c> calls to reads from <c>xanaduLists</c>.</summary>
    public static void AddImageHandles(string blank, IReadOnlyList<BuildImage> images, int bufferCount, List<(int Start, int End, string Text)> spans)
    {
        if (images.Count == 0)
            return;
        foreach (Match call in Regex.Matches(blank, @"\b(?<fn>bindlessSampled|bindlessStorage)\s*\(\s*(?<name>[A-Za-z_]\w*)\s*\)"))
        {
            string name = call.Groups["name"].Value;
            int k = -1;
            for (int i = 0; i < images.Count; i++)
                if (images[i].Name == name) { k = i; break; }
            if (k >= 0 && !spans.Exists(span => call.Index < span.End && span.Start < call.Index + call.Length))
                spans.Add((call.Index, call.Index + call.Length, ImageHandle(bufferCount + k, call.Groups["fn"].Value == "bindlessStorage")));
        }
    }
}
