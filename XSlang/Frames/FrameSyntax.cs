namespace XSlang.Frames;

/// <summary>How a parameter takes its value: as written, <c>in</c>, <c>ref</c> (or <c>inout</c>), or <c>out</c>.</summary>
public enum ParamMode
{
    Plain,
    In,
    Ref,
    Out,
}

/// <summary>
/// One parameter as written: <c>ref Position p</c>, <c>Press[] presses</c>, a bare <c>Frozen</c> (a filter, no name), or
/// <c>!Frozen</c> (without). What it means comes from its type (<see cref="FrameProgram"/>).
/// </summary>
/// <param name="Type">The type as written: a name, dotted (<c>text.Glyph</c>) or generic (<c>Added&lt;Health&gt;</c>).</param>
/// <param name="Name">The parameter's name; null for a bare filter.</param>
/// <param name="Array">Written <c>T[]</c>: each entity's events of type T this frame.</param>
/// <param name="Not">Written <c>!T</c>: the entity must not have it.</param>
public sealed record Param(ParamMode Mode, string Type, string? Name, bool Array, bool Not, int Line)
{
    /// <summary><c>[Changed]</c>: the system runs only over those written since it last ran (§7.9).</summary>
    public bool Changed { get; init; }
}

/// <summary>
/// A function at a file's top level: <c>[attributes] [public] Return Name(params) { body }</c>. Whether it is a list, a
/// system, a look or a helper is the model's to say (<see cref="FrameProgram"/>), from its parameters, its body and who
/// calls it.
/// </summary>
/// <param name="Params">Its parameters; null when they aren't all ones a system could take (a helper's <c>float a[4]</c>).</param>
/// <param name="Body">Inside its braces.</param>
/// <param name="BodyTokens">Its body's tokens, from the first after <c>{</c> to the last before <c>}</c>.</param>
/// <param name="List">Its body read as a list: null when it holds anything a list can't (§5.2).</param>
/// <param name="Calls">Every call in its body: what it reaches as a list or as code.</param>
public sealed record FunctionItem(Span At, int Line, string Return, string Name, IReadOnlyList<Param>? Params, Span Body,
    Range BodyTokens, ListBody? List, IReadOnlyList<FoundCall> Calls) : Item(At, Line);

/// <summary>
/// <c>[Scratch] singleton Name { fields }</c> or <c>singleton Name [: Prefab] { members }</c>: the world's one entity of
/// this kind, made before <c>Start</c> and never destroyed (§5.4). It holds either fields (its own row) or members (as a
/// prefab), never both.
/// </summary>
/// <param name="Fields">Its own fields, when it has them.</param>
/// <param name="Base">The prefab it is built on, when written.</param>
/// <param name="Members">Its components and tags, when it is built as a prefab.</param>
public sealed record SingletonItem(Span At, int Line, string Name, IReadOnlyList<SingletonField> Fields, string? Base,
    IReadOnlyList<PrefabMember> Members, bool Scratch) : Item(At, Line)
{
    /// <summary>Whether a <c>FixedStep</c>'s systems have one of their own beside the frame's (<c>[EachClock]</c>, §7.1).</summary>
    public bool EachClock => AttributeList.Any(a => a.Name == "EachClock");
}

/// <summary>One field of a singleton's own row: <c>uint counts[4] = …;</c>.</summary>
/// <param name="Size">The array length as written; null for one value.</param>
/// <param name="Initial">Its first value as written; null for the type's zero.</param>
public sealed record SingletonField(string Type, string Name, string? Size, string? Initial, int Line);

/// <summary><c>prefab Name [: Base] { members }</c>: a set of components and tags an entity is made from (§5.1).</summary>
public sealed record PrefabItem(Span At, int Line, string Name, string? Base, IReadOnlyList<PrefabMember> Members) : Item(At, Line)
{
    public IReadOnlyList<ReactionBlock>? Reactions { get; init; }
}

/// <summary>A prefab's or singleton's member: <c>Fullscreen;</c> (a tag, or a component at its zero) or <c>DrawOrder(0);</c>.</summary>
/// <param name="Arguments">Its constructor's arguments as written; null when written bare.</param>
public sealed record PrefabMember(string Type, IReadOnlyList<string>? Arguments, int Line);

/// <summary>A field of a <see cref="DeliveryItem"/> or <see cref="RequestItem"/>: <c>Type name[size];</c> or <c>Type name;</c>.</summary>
/// <param name="Size">The array length as written; null for a single row.</param>
public sealed record DeliveryField(string Type, string Name, string? Size, int Line);

/// <summary><c>[public] delivery Name { fields }</c>: a group of inboxes that arrive together with automatic sequence tracking and acknowledgement.</summary>
public sealed record DeliveryItem(Span At, int Line, string Name, IReadOnlyList<DeliveryField> Fields) : Item(At, Line);

/// <summary><c>[public] request Name { fields } answer { fields }</c>: a numbered request outbox paired with a delivery that answers it.</summary>
public sealed record RequestItem(Span At, int Line, string Name, IReadOnlyList<DeliveryField> RequestFields, IReadOnlyList<DeliveryField> AnswerFields) : Item(At, Line);

/// <summary>A call found in a body: <c>Name(…)</c> or <c>alias.Name(…)</c>, with how many arguments it passes.</summary>
/// <param name="Alias">The module alias before the dot; null when the name stands alone.</param>
/// <param name="Generic">A generic argument (<c>Count&lt;Note&gt;()</c>); null without one.</param>
/// <param name="Token">Where its name is in the file's tokens.</param>
public sealed record FoundCall(string? Alias, string Name, int Arguments, string? Generic, int Line, int Token);
