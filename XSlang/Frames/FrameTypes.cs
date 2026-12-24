using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>What a type name in a system's parameters is (§5.1).</summary>
public enum TypeKind
{
    Unknown,
    Component,
    Tag,
    Event,
    Relation,
    Singleton,
    Prefab,
    Entity,
    Pixel,
    Backdrop,

    /// <summary>What a geometry function shapes: a <c>Meshlet</c>, a <c>Corner</c> of a primitive, a <c>GridPoint</c>.</summary>
    Meshlet,
    Corner,
    GridPoint,

    /// <summary>A built-in stream of structural changes: <c>Spawned</c>, <c>Added&lt;T&gt;</c>, … (§5.5).</summary>
    Stream,

    /// <summary>A number, a vector or a matrix: <c>uint</c>, <c>float3</c>, <c>float4x4</c>.</summary>
    Scalar,

    /// <summary>The program's own Slang <c>enum</c>.</summary>
    Enum,

    /// <summary>The program's own Slang <c>struct</c>.</summary>
    Struct,
}

/// <summary>A type a module declares, found by name: its kind and where it is.</summary>
/// <param name="Item">Its declaration; null for a built-in.</param>
public sealed record FrameType(string Name, TypeKind Kind, string? Module, Item? Item);

/// <summary>The kinds the engine gives every program, and what a built-in or scalar name is.</summary>
internal static partial class FrameTypes
{
    /// <summary>The built-in streams with no subject.</summary>
    private static readonly string[] PlainStreams = ["Spawned", "Deleted"];

    /// <summary>The built-in streams that name a component, tag or relation: <c>Added&lt;Health&gt;</c>.</summary>
    private static readonly string[] SubjectStreams = ["Added", "Removed", "TagAdded", "TagRemoved", "RelationAdded", "RelationRemoved"];

    /// <summary>Whether <paramref name="name"/> is a change event's, which nothing else may be called.</summary>
    public static bool IsStream(string name) => Array.IndexOf(PlainStreams, name) >= 0 || Array.IndexOf(SubjectStreams, name) >= 0;

    [GeneratedRegex(@"^(bool|int|uint|float|half|double|int16_t|uint16_t|int64_t|uint64_t)([1-4](x[1-4])?)?$")]
    private static partial Regex ScalarName();

    /// <summary>The colour types a look may return.</summary>
    public static bool IsColour(string type) => type is "colour" or "float4" or "half4";

    /// <summary>A built-in's kind, or null when the name is the program's to declare.</summary>
    public static TypeKind? BuiltIn(string type)
    {
        TypeKind? own = type switch
        {
            "Entity" => TypeKind.Entity,
            "Pixel" => TypeKind.Pixel,
            "Backdrop" => TypeKind.Backdrop,
            "Meshlet" => TypeKind.Meshlet,
            "Corner" => TypeKind.Corner,
            "GridPoint" => TypeKind.GridPoint,
            _ => null,
        };
        if (own is not null)
            return own;
        if (Array.IndexOf(PlainStreams, type) >= 0 || Subject(type) is not null)
            return TypeKind.Stream;
        return ScalarName().IsMatch(type) ? TypeKind.Scalar : null;
    }

    /// <summary>For <c>Added&lt;Health&gt;</c>, <c>("Added", "Health")</c>; null for anything else.</summary>
    public static (string Stream, string Subject)? Subject(string type)
    {
        int open = type.IndexOf('<');
        if (open <= 0 || !type.EndsWith('>'))
            return null;
        string stream = type[..open];
        return Array.IndexOf(SubjectStreams, stream) >= 0 ? (stream, type[(open + 1)..^1]) : null;
    }

    /// <summary>The kind a module's declaration gives its name, or null when it declares no type.</summary>
    public static TypeKind? Of(Item item) => item switch
    {
        ComponentItem => TypeKind.Component,
        TagItem => TypeKind.Tag,
        EventItem => TypeKind.Event,
        RelationItem => TypeKind.Relation,
        SingletonItem => TypeKind.Singleton,
        PrefabItem => TypeKind.Prefab,
        _ => null,
    };

    /// <summary>The name an item declares as a type, when it does.</summary>
    public static string? Name(Item item, string text) => item switch
    {
        ComponentItem c => c.Name,
        TagItem t => t.Name,
        EventItem e => e.Name,
        RelationItem r => r.Name,
        SingletonItem s => s.Name,
        PrefabItem p => p.Name,
        SlangItem { Name: { } name } slang when SlangKind(slang, text) is not null => name,
        _ => null,
    };

    /// <summary>Whether plain Slang declares an <c>enum</c> or a <c>struct</c>.</summary>
    public static TypeKind? SlangKind(SlangItem item, string text)
    {
        string source = item.At.Of(text).TrimStart();
        while (source.StartsWith('['))
            source = source[(source.IndexOf(']') + 1)..].TrimStart();
        if (source.StartsWith("public "))
            source = source[7..].TrimStart();
        return source.StartsWith("enum ") ? TypeKind.Enum : source.StartsWith("struct ") ? TypeKind.Struct : null;
    }

    /// <summary>Whether an event's first field is an <c>Entity</c>: what a <c>T[]</c> parameter groups its rows by (§5.1). Without one they are about nobody, and every entity gets them all.</summary>
    public static bool FirstFieldIsEntity(EventItem item, string text)
    {
        List<Token> tokens = Lexer.Read(item.Body.Of(text), "event", []);
        return tokens.Count > 0 && tokens[0].Is("Entity");
    }
}
