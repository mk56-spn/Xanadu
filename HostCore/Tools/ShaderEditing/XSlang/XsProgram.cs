using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Host.Tools.ShaderEditing;

// The XSlang prototype (Docs/xslang/README.md): a throwaway front end the shader editor runs for a stack whose file
// starts with "// xslang". What it parsed, before it is written out as plain Slang (XsEmit).

/// <summary>One field of a component or struct: its type, its name and how many 32-bit words it takes.</summary>
internal sealed record XsField(string Type, string Name, int Words);

/// <summary>A component: a column per field set, and the mask bit that says an entity holds it.</summary>
internal sealed record XsComponent(string Name, XsField[] Fields, uint Bit)
{
    public int Words => Fields.Sum(part => part.Words);
}

/// <summary>
/// A channel across the CPU/GPU line: an inbox's rows the host writes before the frame runs, an outbox's rows the GPU
/// appends (<c>emit</c>) and the host reads back. A count, then up to <see cref="Capacity"/> rows.
/// </summary>
internal sealed record XsChannel(string Name, XsField[] Fields, bool Inbox)
{
    public uint Capacity => Inbox ? 64u : 1024u;
    public int Words => Fields.Sum(part => part.Words);

    /// <summary>The count's word, then the rows.</summary>
    public uint TotalWords => 1 + Capacity * (uint)Words;
}

/// <summary>A group of systems; a once group runs on the first frame only.</summary>
internal sealed record XsGroup(string Name, bool Once);

/// <summary>What a system runs over.</summary>
internal enum XsDomain { Once, Index, Entity, Pixel, Draw, Inbox }

/// <summary>A column a system reads (in), writes (out) or both (inout).</summary>
internal sealed record XsParam(string Mode, string Type, string Name);

/// <summary>A piece of the file and the line it starts on, so Slang's errors land on the right line.</summary>
internal sealed record XsCode(string Text, int Line);

/// <summary>One system: its header, parsed, and its body as written.</summary>
internal sealed class XsSystem
{
    public required string Name;
    public required string Group;
    public required XsDomain Domain;
    public required int Line;

    /// <summary>An inbox system's inbox.</summary>
    public string Channel = "";

    /// <summary>The row's name: the index, the entity, the pixel or the inbox row.</summary>
    public string Var = "i";

    /// <summary>An index system's bound, checked on the GPU; null when the threads are the bound.</summary>
    public string? Bound;

    /// <summary>Threads an index system starts.</summary>
    public uint Threads = 1;

    public XsParam[] Params = [];
    public string[] With = [];
    public string[] Without = [];
    public XsCode Body = new("", 1);

    // A draw: the corner function, the raster call and the fragment function.
    public string CornerType = "";
    public string CornerVar = "k";
    public XsCode Corner = new("", 1);
    public uint Corners;
    public bool Strip;
    public string FragmentVar = "f";
    public XsCode Fragment = new("", 1);
}

/// <summary>A whole program: the ECS declarations, the systems and the plain Slang between them.</summary>
internal sealed class XsProgram
{
    public required string Label;
    public readonly List<XsComponent> Components = [];
    public readonly Dictionary<string, uint> Tags = [];
    public readonly List<XsGroup> Groups = [];
    public readonly List<XsChannel> Channels = [];
    public readonly List<XsSystem> Systems = [];

    /// <summary>Plain Slang, passed through as written.</summary>
    public readonly List<XsCode> Plain = [];

    /// <summary>The fields of the plain structs, for the corner type.</summary>
    public readonly Dictionary<string, XsField[]> Structs = [];

    /// <summary>Constants with a plain number, for thread counts.</summary>
    public readonly Dictionary<string, string> Consts = [];

    /// <summary>The next free mask bit; bit 0 is "alive".</summary>
    public uint NextBit = 1;

    public XsChannel? Channel(string name) => Channels.FirstOrDefault(channel => channel.Name == name);

    public XsComponent? Component(string name) => Components.FirstOrDefault(component => component.Name == name);

    /// <summary>The mask bit of a component or tag; 0 when it is neither.</summary>
    public uint BitOf(string name) => Component(name)?.Bit is { } bit ? 1u << (int)bit : Tags.TryGetValue(name, out uint tag) ? 1u << (int)tag : 0;
}
