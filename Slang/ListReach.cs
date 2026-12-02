namespace Xanadu.Slang;

/// <summary>
/// A stack's lists reached through pointers instead of bindings (the device layer, Rendering/DeviceLayer.cs): every
/// list a stage declares is a property returning a <c>Ptr&lt;T&gt;</c> (xanadu.store's <c>List&lt;T&gt;</c> under
/// <see cref="Define"/>) from its address in one uniform block at <see cref="Slot"/>, so a stage binds none of them
/// and SDL_GPU's 8 storage buffers a pass stop counting lists. The host pushes every list's address in
/// <see cref="StackBuild.Buffers"/> order, as a ulong each. Always: the device layer is required (Docs/host.md).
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
    public static string Declared(string type, string name, int k)
    {
        string pair = (k & 1) == 1 ? "zw" : "xy";
        return $"property List<{type}> {name} {{ get {{ uint2 a = xanaduLists.at[{k / 2}].{pair}; return List<{type}>(uint64_t(a.x) | (uint64_t(a.y) << 32)); }} }}";
    }
}
