using Friflo.Engine.ECS;

namespace XSlang;

// The analysis's data (Docs/xslang/analysis.md §2). A stack is a file entity per file; under each, a word entity per
// token and an item entity per top-level item; problems hang off the file they are in. Kinds are tags.

/// <summary>A file's label: what problems carry (<c>bends.xs</c>, or the stack's path to it).</summary>
public struct Label(string value) : IComponent
{
    public string Value = value;
}

/// <summary>A file's text, as written.</summary>
public struct SourceText(string value) : IComponent
{
    public string Value = value;
}

/// <summary>A word: one token of a file, with its text and place, and which of the file's words it is (they are its first children).</summary>
public struct Lexeme(Token token, int index) : IComponent
{
    public Token Token = token;
    public int Index = index;
}

/// <summary>An item: what the parser read at a file's top level (a declaration, a system, a use, plain Slang).</summary>
public struct Parsed(Item item) : IComponent
{
    public Item Item = item;
}

/// <summary>The name an item declares, indexed: every item of a name is one lookup away.</summary>
public struct Named(string value) : IIndexedComponent<string>
{
    public string Value = value;

    public readonly string GetIndexedValue() => Value;
}

/// <summary>On a word: the item it names (this <c>look</c> is that function).</summary>
public struct Means(Entity target) : ILinkComponent
{
    public Entity Target = target;

    public readonly Entity GetIndexedValue() => Target;
}

/// <summary>On an item: the word that is its name where it is declared.</summary>
public struct Declares(Entity name) : ILinkComponent
{
    public Entity Name = name;

    public readonly Entity GetIndexedValue() => Name;
}

/// <summary>On a problem: the item or word it is about.</summary>
public struct About(Entity target) : ILinkComponent
{
    public Entity Target = target;

    public readonly Entity GetIndexedValue() => Target;
}

/// <summary>A problem: what is wrong, and the line it is on (from 1).</summary>
public struct Problem(string text, int line) : IComponent
{
    public string Text = text;
    public int Line = line;
}

/// <summary>What an item is.</summary>
public static class Kind
{
    public struct List : ITag;
    public struct Image : ITag;
    public struct Resource : ITag;
    public struct Inbox : ITag;
    public struct Outbox : ITag;
    public struct Block : ITag;
    public struct Query : ITag;
    public struct Pool : ITag;
    public struct Module : ITag;
    public struct Import : ITag;
    public struct Component : ITag;
    public struct Event : ITag;
    public struct Relation : ITag;
    public struct Tag : ITag;
    public struct Prefab : ITag;
    public struct Singleton : ITag;
    public struct Uniform : ITag;
    public struct Texture : ITag;
    public struct System : ITag;

    /// <summary>A top-level call of a library system: <c>present(shown);</c>.</summary>
    public struct Use : ITag;

    /// <summary>Plain Slang: a function, a struct, a constant, an import.</summary>
    public struct Slang : ITag;

    /// <summary>A name after the first of a top-level statement: <c>B</c> in <c>const uint A = 0, B = 1;</c>.</summary>
    public struct Global : ITag;

    /// <summary>An entity a scene names: <c>Dial</c> in <c>draw.Group Dial { … }</c>, which systems take by that name.</summary>
    public struct Placed : ITag;

    // Declared inside a body or a struct (Bodies layer): each an entity under its scope.

    /// <summary>A local: <c>float x = 1;</c>, <c>let x = …</c>, a for's index.</summary>
    public struct Local : ITag;

    /// <summary>A function's parameter.</summary>
    public struct Parameter : ITag;

    /// <summary>A field of a struct or component.</summary>
    public struct Field : ITag;

    /// <summary>A function declared in a body or a struct (a method).</summary>
    public struct Function : ITag;

    /// <summary>A type a function or a struct is written over: <c>S</c> in <c>paint&lt;S : IShape&gt;(S shape)</c>.</summary>
    public struct TypeParameter : ITag;

    /// <summary>One of an enum's cases: <c>Meter</c> in <c>enum Kind { Caption, Meter }</c>.</summary>
    public struct Case : ITag;

    /// <summary>What a system's domain or launch names: <c>px</c> in <c>each pixel px in shown</c>, a fragment's input.</summary>
    public struct Domain : ITag;
}

/// <summary>What a scope is: the run of text whose declarations it holds.</summary>
public static class Scope
{
    /// <summary>A function: from its parameters' <c>(</c> to its body's <c>}</c>.</summary>
    [TagName("Scope.Function")]
    public struct Function : ITag;

    /// <summary>A struct's or a component's body: its fields and methods.</summary>
    [TagName("Scope.Struct")]
    public struct Struct : ITag;

    /// <summary>A system, header and body.</summary>
    [TagName("Scope.System")]
    public struct System : ITag;

    /// <summary>Any other block, or a loop from its header's <c>(</c>.</summary>
    [TagName("Scope.Block")]
    public struct Block : ITag;
}

/// <summary>On a scope: the offsets it covers, and where its body's <c>{</c> is (its start when it has no header).</summary>
public struct Reach(int start, int open, int end) : IComponent
{
    public int Start = start;
    public int Open = open;
    public int End = end;
}

/// <summary>On a name word: the innermost scope it is written in. Words at a file's top level have none.</summary>
public struct Inside(Entity scope) : ILinkComponent
{
    public Entity Scope = scope;

    public readonly Entity GetIndexedValue() => Scope;
}

/// <summary>On a local, parameter or field: its type as written, without array sizes (<c>float2</c>, <c>State</c>), a module's alias (<c>ui.Box</c>) or a pointer's <c>*</c>.</summary>
public struct TypeName(string value) : IComponent
{
    public string Value = value;
}

/// <summary>Why a declaration does nothing, for an editor to fade it (the Fade rules).</summary>
public static class Fade
{
    /// <summary>Nothing names it after its declaration.</summary>
    public struct NeverUsed : ITag;

    /// <summary>A field read but never given a value, so always 0.</summary>
    public struct NeverGiven : ITag;

    /// <summary>A local or field given values nothing reads.</summary>
    public struct NeverRead : ITag;

    /// <summary>A member a use may name, but whose receiver's type isn't known, so it can't be said: never faded.</summary>
    public struct Unsure : ITag;
}

/// <summary>What a word is.</summary>
public static class Word
{
    /// <summary>A name or a keyword (letters, digits and _).</summary>
    public struct Name : ITag;

    /// <summary>A name right after a dot or an arrow: a field or a method, never a name of its own.</summary>
    public struct Member : ITag;

    /// <summary>One of XSlang's own words where the parser read it as one (<c>each</c>, <c>of</c>, <c>into frame</c>).</summary>
    public struct Keyword : ITag;

    /// <summary>A name that means nothing the texts, or the modules they use, declare: the host's to know, or a mistake.</summary>
    public struct Unknown : ITag;

    /// <summary>A member of a receiver whose type isn't known, several structs having one of that name: what it means is the first of them, not for certain.</summary>
    public struct Guessed : ITag;

    /// <summary>A use that sets what it names and doesn't read it: <c>x = 2</c>.</summary>
    public struct Given : ITag;

    /// <summary>A use that reads and changes what it names: <c>x += 1</c>, <c>x++</c>, <c>x.paint(…)</c>.</summary>
    public struct Changed : ITag;
}

/// <summary>What a word shows as, worked out by the Paint layer (<see cref="PaintWords"/>): for an editor's colours.</summary>
public enum WordRole
{
    /// <summary>One of XSlang's own words.</summary>
    Keyword,

    /// <summary>A system: where it is declared, and named after <c>after</c>.</summary>
    System,

    /// <summary>A fragment function (<c>shade</c>, or called in an <c>each fragment</c> block) and the <c>fragment</c> keyword.</summary>
    Fragment,

    /// <summary>A plain Slang function of the stack.</summary>
    Function,

    /// <summary>A module's name or alias: <c>ui</c> in <c>using ui.ui2d as ui;</c> and in <c>ui.Box</c>.</summary>
    Namespace,

    /// <summary>A field of one of the stack's types, where it is declared and named.</summary>
    Member,

    /// <summary>What an attribute is called, and the modes it takes: <c>Blend</c> and <c>Premultiplied</c> in <c>[Blend(Premultiplied)]</c>.</summary>
    Attribute,

    /// <summary>A type the stack declares: a struct, a component, a tag.</summary>
    Type,

    /// <summary>A value the stack declares, at any scope: a list, image, resource, inbox, outbox, block, query, uniform, texture or constant; a local, a parameter, a domain's name, an enum's case.</summary>
    Value,
}

/// <summary>On a word: what it shows as.</summary>
public struct Role(WordRole value) : IComponent
{
    public WordRole Value = value;
}

/// <summary>How bad a problem is.</summary>
public static class Severity
{
    /// <summary>The stack can't compile.</summary>
    public struct Error : ITag;
}
