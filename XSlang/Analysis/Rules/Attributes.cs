using Friflo.Engine.ECS;

namespace XSlang;

// Lint, what attributes say. The parser takes any attributes written before a declaration or a system (Item.Said);
// these rules say which each takes and which go together.

/// <summary>Rule: a declaration or a system takes only its own attributes (a component, tag, query or inbox none).</summary>
internal sealed class AttributesFitTheirKind : Rule<Item>
{
    protected override void Check(Item parsed, Entity item)
    {
        if (Allowed(parsed) is not var (what, allowed))
            return;
        if (parsed.AttributeList.FirstOrDefault(attribute => Array.IndexOf(allowed, attribute.Name) < 0) is { } other)
            Problem(item, parsed.Line, allowed.Length == 0
                ? $"{what} takes no attributes, not [{other.Name}]"
                : $"{what} takes {string.Join(", ", allowed.Select(name => $"[{name}]"))}; not [{other.Name}]");
    }

    private static (string What, string[] Allowed)? Allowed(Item item) => item switch
    {
        ListItem => ("a list", ["Kept", "Shared", "Host", "Cached", "History"]),
        ImageItem => ("an image", ["Cached", "Kept", "Shared", "View", "Precise", "Compact", "Depth", "Scale", "Clear", "History"]),
        ResourceItem => ("a resource", ["Shared"]),
        BlockItem => ("a block", ["Cached", "Shared"]),
        ComponentItem => ("a component", ["Saved", "Uncompared", "CanSwitch"]),
        PoolItem { Kind: PoolKind.Surface } => ("a pool Surface", []),
        PoolItem => ("a pool", ["Uncompared"]),
        EventItem => ("an event", ["EachClock"]),
        RelationItem => ("a relation", ["Saved"]),
        TagItem => ("a tag", ["Saved", "CanSwitch"]),
        QueryItem => ("a query", []),
        InboxItem => ("an inbox", []),
        OutboxItem => ("an outbox", ["Shared"]),
        TextureItem => ("a texture", ["Layers"]),
        SystemItem => ("a system", ["OrderDepth", "Opaque", "Fitted", "Stencil"]),
        _ => null,
    };
}

/// <summary>Rule: a thing is kept one way (a list one of [Kept], [Shared], [Host], [Cached] or [History]; an image or a block likewise).</summary>
internal sealed class KeptOneWay : Rule<Item>
{
    protected override void Check(Item parsed, Entity item)
    {
        foreach (var (why, names) in Ways(parsed))
        {
            if (names.Count(name => parsed.AttributeList.Any(attribute => attribute.Name == name)) > 1)
                Problem(item, parsed.Line, why);
        }
    }

    private static (string Why, string[] Names)[] Ways(Item item) => item switch
    {
        ListItem => [("a list is one of [Kept], [Shared], [Host], [Cached] or a [History]", ["Kept", "Shared", "Host", "Cached", "History"])],
        ImageItem =>
        [
            ("an image is one of [Cached], [Kept], [Shared] or a [History]", ["Cached", "Kept", "Shared", "History"]),
            ("an image is one of [Precise], [Compact] or [Depth]", ["Precise", "Compact", "Depth"]),
        ],
        BlockItem => [("a [Shared] block is the frame's, kept like any list; it isn't [Cached] too", ["Cached", "Shared"])],
        _ => [],
    };
}

/// <summary>Rule: <c>[History(x)]</c>, <c>[Scale(s)]</c>, <c>[Clear(v)]</c> and <c>[Fitted(f)]</c> take a value.</summary>
internal sealed class AttributesTakeValues : Rule<Item>
{
    private static readonly string[] Valued = ["History", "Scale", "Clear", "Fitted", "Stencil"];

    protected override void Check(Item parsed, Entity item)
    {
        if (parsed.AttributeList.FirstOrDefault(attribute => attribute.Value is null && Array.IndexOf(Valued, attribute.Name) >= 0) is { } bare)
            Problem(item, bare.Line, $"[{bare.Name}(…)] takes a value");
        if (parsed.AttributeList.FirstOrDefault(attribute => attribute.Value is not null && attribute.Name == "Saved") is { } valued)
            Problem(item, valued.Line, "[Saved] takes no value");
    }
}

/// <summary>Rule: <c>[Stencil(...)]</c> names one of the stencil modes.</summary>
internal sealed class StencilIsAMode : SystemRule
{
    private static readonly string[] Modes = ["Volume", "Equal", "NotEqual", "Clear"];

    protected override void Check(SystemItem system, Entity item)
    {
        if (system.AttributeList.FirstOrDefault(attribute => attribute.Name == "Stencil") is { } stencil && stencil.Value is { } value
            && Array.IndexOf(Modes, value.Trim()) < 0)
            Problem(item, stencil.Line, $"[Stencil({value})]: a stencil mode is {string.Join(", ", Modes)}");
    }
}

/// <summary>Rule: a <c>[History]</c> list is its source's size, so it writes none.</summary>
internal sealed class HistoryListIsSourceSized : Rule<Kind.List, ListItem>
{
    protected override void Check(ListItem list, Entity item)
    {
        if (list is { History: { } previous, Size: not null })
            Problem(item, list.Line, $"a [History] list is its source's size: [History({previous})] list {list.Type} {list.Name};");
    }
}

/// <summary>Rule: a list the host sizes (<c>name[]</c>) is the stack's own: never [Shared] or [Cached].</summary>
internal sealed class HostSizedListIsOwn : Rule<Kind.List, ListItem>
{
    protected override void Check(ListItem list, Entity item)
    {
        if (list is { Size: null, History: null } && (list.Shared || list.Cached))
            Problem(item, list.Line, "a list the host sizes is the stack's own: it takes no [Shared] or [Cached] ([Host] lets the host write rows too)");
    }
}

/// <summary>Rule: a <c>[Shared]</c> outbox is the frame's, so its size is written.</summary>
internal sealed class SharedOutboxIsSized : Rule<Kind.Outbox, OutboxItem>
{
    protected override void Check(OutboxItem outbox, Entity item)
    {
        if (outbox is { Shared: true, Size: null })
            Problem(item, outbox.Line, $"a [Shared] outbox is the frame's, so its size is written: [Shared] outbox {outbox.Type} {outbox.Name}[n];");
    }
}

/// <summary>Rule: a <c>[View]</c> is the canvas drawn again each frame at the screen's size: <c>[View] image float4 name;</c> and nothing else.</summary>
internal sealed class ViewIsPlain : Rule<Kind.Image, ImageItem>
{
    protected override void Check(ImageItem image, Entity item)
    {
        if (!image.View)
            return;
        if (image.Previous is not null)
            Problem(item, image.Line, "a [History] image is its source's last frame, so it is nothing else");
        else if (image.Life != ImageLife.Frame)
            Problem(item, image.Line, "a [View] is the canvas drawn again each frame, so it is neither [Cached], [Kept] nor [Shared]");
        else if (image.Texel is not null)
            Problem(item, image.Line, "a [View] is the canvas's own texels, compact already");
        else if (image.Type != "float4" || image.Scale is not null || image.Width is not null || image.Clear is not null)
            Problem(item, image.Line, $"a [View] is the canvas drawn again, the screen's size, so it takes nothing else: [View] image float4 {image.Name};");
    }
}

/// <summary>Rule: an image is the box's size scaled (<c>[Scale(s)]</c>), a fixed size (<c>[w, h]</c>), or its [History] source's size: one of them.</summary>
internal sealed class ImageSizedOneWay : Rule<Kind.Image, ImageItem>
{
    protected override void Check(ImageItem image, Entity item)
    {
        if (image.View)
            return;
        if (image.Scale is not null && image.Width is not null)
            Problem(item, image.Line, $"an image is the box's size scaled or a fixed size, not both: [Scale(s)] or {image.Name}[w, h]");
        else if (image.Previous is not null && (image.Scale is not null || image.Width is not null))
            Problem(item, image.Line, "a [History] image is its source's size");
    }
}

/// <summary>Rule: a uniform starts at a value written as an attribute (<c>[Default(…)]</c>), never as <c>= value</c>.</summary>
internal sealed class UniformValueIsAnAttribute : Rule<Kind.Uniform, UniformItem>
{
    protected override void Check(UniformItem uniform, Entity item)
    {
        if (After(item) is { } next && next.Is("="))
            Problem(item, next.Line, $"{uniform.Name} starts at a value written as an attribute: [Default(…)] uniform {uniform.Type} {uniform.Name};");
    }
}
