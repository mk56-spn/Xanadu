using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Which stage an entry is compiled for; it decides where SDL_GPU wants the world and the frame bound.</summary>
internal enum XsStage { Compute, Pixel, Vertex, Fragment }

/// <summary>
/// The XSlang prototype's writer, the part every entry shares: the world's layout, the components as structs with
/// their column loads and stores, the plain Slang, and the four structural statements rewritten to world calls.
/// </summary>
/// <remarks>
/// The world is one buffer of 32-bit words: a header (word 0 the high-water count, word 1 the free list's length),
/// then the live masks, the next masks (what the flush makes live), the free list, then a column per component field
/// set. Bit 0 of a mask is "alive"; the components and tags have a bit each after it.
/// </remarks>
internal static partial class XsEmit
{
    /// <summary>Entities the world holds.</summary>
    public const uint Capacity = 65536;

    private const uint HeaderWords = 16;

    /// <summary>The world's size in words.</summary>
    public static uint Words(XsProgram program) =>
        HeaderWords + Capacity * 3 + (uint)program.Components.Sum(component => component.Words) * Capacity
        + (uint)program.Channels.Sum(channel => channel.TotalWords);

    /// <summary>A channel's first byte in the world (its count; the rows follow), after every component's columns.</summary>
    public static uint Offset(XsProgram program, XsChannel of)
    {
        uint words = HeaderWords + Capacity * 3 + (uint)program.Components.Sum(component => component.Words) * Capacity;
        foreach (XsChannel channel in program.Channels.TakeWhile(channel => channel != of))
            words += channel.TotalWords;
        return words * 4;
    }

    /// <summary>A component's first byte in the world.</summary>
    private static uint Offset(XsProgram program, XsComponent of)
    {
        uint words = HeaderWords + Capacity * 3;
        foreach (XsComponent component in program.Components.TakeWhile(component => component != of))
            words += (uint)component.Words * Capacity;
        return words * 4;
    }

    /// <summary>Everything an entry of <paramref name="stage"/> starts with.</summary>
    public static StringBuilder Common(XsProgram program, XsStage stage)
    {
        var text = new StringBuilder();
        text.Append($$"""
            #line 1 "xslang (generated)"
            typealias Entity = uint;
            static const uint XS_NONE = 0xFFFFFFFFu;
            static const uint XS_CAP = {{Capacity}}u;
            static const uint XS_WORDS = {{Words(program)}}u;
            static const uint XS_MASK = {{HeaderWords * 4}}u;
            static const uint XS_NEXT = XS_MASK + XS_CAP * 4u;
            static const uint XS_FREE = XS_NEXT + XS_CAP * 4u;
            struct XsFrame { float time; float dt; float2 size; };
            struct XsPixel { uint2 xy; float4 value; };

            """);
        text.Append(stage switch
        {
            XsStage.Compute => "[[vk::binding(0, 2)]] ConstantBuffer<XsFrame> frame;\n[[vk::binding(0, 1)]] RWByteAddressBuffer xsWorld;\n",
            XsStage.Pixel => "[[vk::binding(0, 2)]] ConstantBuffer<XsFrame> frame;\n[[vk::binding(0, 1)]] [[vk::image_format(\"rgba8\")]] RWTexture2D<float4> xsScreen;\n"
                + "[[vk::binding(1, 1)]] RWByteAddressBuffer xsWorld;\n",
            XsStage.Vertex => "[[vk::binding(0, 1)]] ConstantBuffer<XsFrame> frame;\n[[vk::binding(0, 0)]] ByteAddressBuffer xsWorld;\n",
            _ => "[[vk::binding(0, 3)]] ConstantBuffer<XsFrame> frame;\n[[vk::binding(0, 2)]] ByteAddressBuffer xsWorld;\n",
        });
        text.Append("""
            uint xsCount() { return min(xsWorld.Load(0), XS_CAP); }
            uint xsMask(uint e) { return xsWorld.Load(XS_MASK + e * 4u); }
            uint xsPcg(uint v) { uint s = v * 747796405u + 2891336453u; uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u; return (w >> 22u) ^ w; }
            float hash(uint i) { return float(xsPcg(i)) / 4294967295.0; }
            float2 hash2(uint i) { return float2(hash(i), hash(i ^ 0x9E3779B9u)); }
            float3 hash3(uint i) { return float3(hash(i), hash(i ^ 0x9E3779B9u), hash(i ^ 0x85EBCA6Bu)); }

            """);
        bool writes = stage is XsStage.Compute or XsStage.Pixel;
        if (writes)
            text.Append(Structural);
        foreach (XsComponent component in program.Components)
            Component(text, program, component, writes);
        foreach (XsChannel channel in program.Channels)
            Channel(text, program, channel, writes);
        foreach (XsCode code in program.Plain)
            Code(text, program.Label, code);
        return text.Append("#line 1 \"xslang (generated)\"\n");
    }

    /// <summary>A piece of the file, at its own line.</summary>
    public static void Code(StringBuilder text, string label, XsCode code) =>
        text.Append($"#line {code.Line} \"{label}\"\n").Append(code.Text).Append('\n');

    /// <summary>The structural changes: all of them wait for the group's flush, by writing the next masks only.</summary>
    private const string Structural = """
        uint xsSpawn(uint bits)
        {
            uint left; xsWorld.InterlockedAdd(4u, 0xFFFFFFFFu, left);
            uint e;
            if (int(left) > 0)
                e = xsWorld.Load(XS_FREE + (left - 1u) * 4u);
            else
            {
                uint undone; xsWorld.InterlockedAdd(4u, 1u, undone);
                xsWorld.InterlockedAdd(0u, 1u, e);
                if (e >= XS_CAP)
                    return XS_NONE;
            }
            uint was; xsWorld.InterlockedExchange(XS_NEXT + e * 4u, 1u | bits, was);
            return e;
        }
        void xsTag(uint e, uint bits) { if (e < XS_CAP) { uint was; xsWorld.InterlockedOr(XS_NEXT + e * 4u, bits, was); } }
        void xsUntag(uint e, uint bits) { if (e < XS_CAP) { uint was; xsWorld.InterlockedAnd(XS_NEXT + e * 4u, ~bits, was); } }
        void xsDespawn(uint e) { if (e < XS_CAP) { uint was; xsWorld.InterlockedExchange(XS_NEXT + e * 4u, 0u, was); } }

        """;

    private static void Component(StringBuilder text, XsProgram program, XsComponent component, bool writes)
    {
        string name = component.Name;
        Struct(text, name, component.Fields);
        uint offset = Offset(program, component), bytes = (uint)component.Words * 4;
        (string loads, string stores) = Fields(component.Fields);
        text.Append($"{name} xsLoad_{name}(uint e) {{ {name} v; uint a = {offset}u + e * {bytes}u;{loads} return v; }}\n");
        if (writes)
            text.Append($"void xsStore_{name}(uint e, {name} v) {{ uint a = {offset}u + e * {bytes}u;{stores} }}\n");
    }

    /// <summary>A struct of the fields, with a constructor taking them all.</summary>
    private static void Struct(StringBuilder text, string name, XsField[] fields)
    {
        string declared = string.Join(" ", fields.Select(field => $"{field.Type} {field.Name};"));
        string args = string.Join(", ", fields.Select(field => $"{field.Type} {field.Name}"));
        string sets = string.Join(" ", fields.Select(field => $"this.{field.Name} = {field.Name};"));
        text.Append($"struct {name} {{ {declared} __init() {{}} __init({args}) {{ {sets} }} }};\n");
    }

    /// <summary>The loads into <c>v</c> and the stores from it, field by field from byte <c>a</c>.</summary>
    private static (string Loads, string Stores) Fields(XsField[] fields)
    {
        var loads = new StringBuilder();
        var stores = new StringBuilder();
        uint at = 0;
        foreach (XsField field in fields)
        {
            loads.Append($" v.{field.Name} = xsWorld.Load<{field.Type}>(a + {at}u);");
            stores.Append($" xsWorld.Store<{field.Type}>(a + {at}u, v.{field.Name});");
            at += (uint)field.Words * 4;
        }

        return (loads.ToString(), stores.ToString());
    }

    /// <summary>An inbox's rows read by index, its count; an outbox's emit, where the stage may write.</summary>
    private static void Channel(StringBuilder text, XsProgram program, XsChannel channel, bool writes)
    {
        string name = channel.Name;
        Struct(text, name, channel.Fields);
        uint offset = Offset(program, channel), bytes = (uint)channel.Words * 4;
        (string loads, string stores) = Fields(channel.Fields);
        text.Append($"uint xsCount_{name}() {{ return min(xsWorld.Load({offset}u), {channel.Capacity}u); }}\n");
        text.Append($"{name} xsRow_{name}(uint i) {{ {name} v; uint a = {offset + 4}u + i * {bytes}u;{loads} return v; }}\n");
        if (writes && !channel.Inbox)
            text.Append($"void xsEmit_{name}({name} v) {{ uint i; xsWorld.InterlockedAdd({offset}u, 1u, i); if (i < {channel.Capacity}u) {{ uint a = {offset + 4}u + i * {bytes}u;{stores} }} }}\n");
    }

    /// <summary>A body with spawn, despawn, add, remove, "is none" and merge rewritten; its lines stay where they were.</summary>
    public static string Body(XsProgram program, string body, bool fragment)
    {
        body = Kept(Spawn(), body, match => $"xsSpawn({Bits(program, match.Groups["names"].Value, tagsOnly: true)}u)");
        body = Kept(Add(), body, match =>
        {
            string what = match.Groups["what"].Value.Trim(), to = match.Groups["to"].Value;
            if (Constructed().Match(what) is { Success: true } made && program.Component(made.Groups["name"].Value) is { } component)
                return $"xsStore_{component.Name}({to}, {what}); xsTag({to}, {1u << (int)component.Bit}u);";
            uint bit = program.Tags.TryGetValue(what, out uint tag) ? 1u << (int)tag
                : throw new InvalidOperationException($"{program.Label}: error: 'add {what}': add a component's value (Name(…)) or a tag");
            return $"xsTag({to}, {bit}u);";
        });
        body = Kept(Remove(), body, match => $"xsUntag({match.Groups["from"].Value}, {Bits(program, match.Groups["what"].Value, tagsOnly: false)}u);");
        body = Kept(Despawn(), body, match => $"xsDespawn({match.Groups["e"].Value});");
        body = Kept(Emit(), body, match => program.Channel(match.Groups["name"].Value) is { Inbox: false } outbox
            ? $"xsEmit_{outbox.Name}({match.Groups["what"].Value});"
            : throw new InvalidOperationException($"{program.Label}: error: 'emit {match.Groups["name"].Value}': emit names an outbox"));
        body = Kept(IsNone(), body, match => $"({match.Groups["e"].Value} == XS_NONE)");
        if (fragment)
            body = Kept(Merge(), body, match => $"return {match.Groups["value"].Value};");
        return body;
    }

    private static uint Bits(XsProgram program, string names, bool tagsOnly)
    {
        uint bits = 0;
        foreach (string name in names.Split(',').Select(name => name.Trim()))
        {
            uint bit = tagsOnly && !program.Tags.ContainsKey(name) ? 0 : program.BitOf(name);
            bits |= bit != 0 ? bit : throw new InvalidOperationException($"{program.Label}: error: '{name}' is no tag");
        }

        return bits;
    }

    /// <summary>The match replaced, padded with the lines it spanned so the next lines keep their numbers.</summary>
    private static string Kept(Regex pattern, string text, MatchEvaluator replace) =>
        pattern.Replace(text, match => replace(match) + new string('\n', match.Value.Count(c => c == '\n')));

    [GeneratedRegex(@"\bspawn\s+(?<names>\w+(?:\s*,\s*\w+)*)")]
    private static partial Regex Spawn();

    [GeneratedRegex(@"\badd\s+(?<what>.+?)\s+to\s+(?<to>\w+)\s*;", RegexOptions.Singleline)]
    private static partial Regex Add();

    [GeneratedRegex(@"\bremove\s+(?<what>\w+)\s+from\s+(?<from>\w+)\s*;")]
    private static partial Regex Remove();

    [GeneratedRegex(@"\bemit\s+(?<what>(?<name>\w+)\s*\(.*?\))\s*;", RegexOptions.Singleline)]
    private static partial Regex Emit();

    [GeneratedRegex(@"\bdespawn\s+(?<e>\w+)\s*;")]
    private static partial Regex Despawn();

    [GeneratedRegex(@"\b(?<e>\w+)\s+is\s+none\b")]
    private static partial Regex IsNone();

    [GeneratedRegex(@"\bmerge\s+(?<value>.+?)\s+into\s+screen\s*;", RegexOptions.Singleline)]
    private static partial Regex Merge();

    [GeneratedRegex(@"^(?<name>\w+)\s*\(")]
    private static partial Regex Constructed();
}
