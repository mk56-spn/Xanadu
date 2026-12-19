using System.Runtime.InteropServices;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How the CPU writes a component by name (Docs/xslang/spine.md §8.6 stage 2, step 1). Every plan gets two inboxes, a
/// record per change (<see cref="SpineCpuRecord"/>) and the words of the values they add, and a first step that plays
/// them back as <c>add</c> / <c>remove</c>, the way <c>ui2d_ingest</c> plays back its rows. Records later in the inbox
/// win over earlier ones for the same entity and kind.
/// </summary>
public static class SpineCpuComponents
{
    /// <summary>The inbox of <see cref="SpineCpuRecord"/>s (named as the compiler names what it makes, so IDE builds leave it unwatched).</summary>
    public const string Records = "_spineCpuRecords";

    /// <summary>The inbox of <c>uint</c> words the records' values sit in.</summary>
    public const string Words = "_spineCpuWords";

    /// <summary>The step that plays them back.</summary>
    public const string Step = "spine_cpu_components";

    /// <summary>The source every plan is compiled with, first so its step comes before every other.</summary>
    public static (string Label, string Text) Source => ("spine_cpu_components.xs", $$"""
        struct SpineCpuRecord { uint entity; uint kind; uint op; uint at; uint words; };

        inbox SpineCpuRecord {{Records}};
        inbox uint {{Words}};

        system {{Step}}
            each i < {{Records}}.count
        {
            SpineCpuRecord r = {{Records}}[i];
            _spineCpuWrite(r.entity, r.kind, r.op, {{Words}} + r.at, r.words);
        }
        """);
}

/// <summary>
/// One change the CPU makes to an entity: <see cref="Op"/> is <see cref="Add"/> or <see cref="Remove"/>; an added
/// component's value is <see cref="WordCount"/> words from <see cref="At"/> in the words inbox (none for a tag).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct SpineCpuRecord(uint Entity, uint Kind, uint Op, uint At, uint WordCount)
{
    public const uint Add = SpineWorldAbi.OpAdd, Remove = SpineWorldAbi.OpRemove;
}
