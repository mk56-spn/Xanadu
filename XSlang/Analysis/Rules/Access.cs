using Friflo.Engine.ECS;

namespace XSlang;

// Lint, what a system says it touches (grammar.md §3, "Order comes from data").

/// <summary>Rule: every name after <c>in</c> or <c>out</c> is a list, image, resource, block or query of the stack.</summary>
internal sealed class AccessNamesADeclaration : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Reads.Concat(system.Writes).FirstOrDefault(name => !Valid(name)) is { } missing)
            Problem(item, system.Line, $"{system.Name} says in or out {missing}, which isn't a list, image, resource, block or query of the stack");
    }

    private bool Valid(string name) => name.IndexOf('.') is var dot and > 0
        ? Declared(name[..dot]) is BlockItem
        : Declared(name) is not null;
}

/// <summary>Rule: an inbox is the host's to write, so a system only reads it.</summary>
internal sealed class InboxesAreRead : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Writes.FirstOrDefault(name => Declared(name) is InboxItem) is { } handed)
            Problem(item, system.Line, $"{handed} is an inbox: the host writes it, so {system.Name} reads it");
    }
}

/// <summary>Rule: a <c>[View]</c> image is the host's to draw, so a system only reads it (not by writes, not as its pixels).</summary>
internal sealed class ViewsAreRead : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        IEnumerable<string> written = system.Domain is PixelDomain over ? system.Writes.Append(over.Image) : system.Writes;
        if (written.FirstOrDefault(name => Declared(name) is ImageItem { View: true }) is { } viewed)
            Problem(item, system.Line, $"{viewed} is a [View]: the host draws it, so {system.Name} reads it");
    }
}

/// <summary>Rule: the list a system's rows are, or the image its pixels are, is declared.</summary>
internal sealed class DomainIsDeclared : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Own is { } own && !own.Contains('.') && !own.Contains('[') && Declared(own) is null)
            Problem(item, system.Line, $"{system.Name} runs over {own}, which isn't declared");
    }
}

/// <summary>Rule: <c>each entity e … in q</c> names a query.</summary>
internal sealed class QueryDomainIsAQuery : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is EntityDomain { Query: { } query } && Declared(query) is not QueryItem)
            Problem(item, system.Line, $"{system.Name} runs over {query}, which isn't a query");
    }
}
