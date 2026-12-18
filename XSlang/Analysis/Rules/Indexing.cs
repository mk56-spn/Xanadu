using Friflo.Engine.ECS;

namespace XSlang;

// Lint, indexed and link components and value filters on queries.

/// <summary>
/// Rule: an indexed component holds one <c>uint</c>, <c>int</c> or <c>float</c> field (its indexed value); a link component
/// holds one <c>Entity</c> field (the entity it links to).
/// </summary>
internal sealed class IndexedComponentIsOneField : Rule<Kind.Component, ComponentItem>
{
    protected override void Check(ComponentItem component, Entity item)
    {
        if (component.Index == ComponentIndexKind.None)
            return;
        string what = component.Index == ComponentIndexKind.Link ? "link component" : "indexed component";
        string required = component.Index == ComponentIndexKind.Link ? "one Entity field: link component " + component.Name + " { Entity target; }"
            : "one uint, int or float field: indexed component " + component.Name + " { uint key; }";
        string text = item.Parent.GetComponent<SourceText>().Value;
        if (ComponentField.OneField(component.Body.Of(text)) is not var (type, _))
        {
            Problem(item, component.Line, $"{what} {component.Name} is {required}");
            return;
        }
        if (component.Index == ComponentIndexKind.Link && type != "Entity")
            Problem(item, component.Line, $"link component {component.Name} holds one Entity field; not {type}: {required}");
        else if (component.Index == ComponentIndexKind.Value && !ComponentField.IsValueType(type))
            Problem(item, component.Line, $"indexed component {component.Name} holds one uint, int or float field; not {type}: {required}");
    }
}

/// <summary>
/// Rule: <c>where Name == value</c> / <c>where Name between min and max</c> names an indexed or link component, is a range
/// only on a value component, and reads no column or entity name (the filter is one key for the whole dispatch).
/// </summary>
internal sealed class ValueFilterNamesAnIndexedComponent : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is not EntityDomain { Where: { } filter } domain)
            return;
        ComponentItem? component = ComponentNamed(filter.Name);
        if (component is null || component.Index == ComponentIndexKind.None)
        {
            Problem(item, system.Line, $"{system.Name} filters on {filter.Name}, which isn't an indexed or link component; declare it with indexed component {filter.Name} {{ … }} or link component {filter.Name} {{ … }}");
            return;
        }
        if (filter.IsRange && component.Index == ComponentIndexKind.Link)
        {
            Problem(item, system.Line, $"{system.Name}'s between filter only takes an indexed value component, not link {filter.Name}");
            return;
        }
        HashSet<string> banned = [domain.Entity, .. domain.Columns.Select(column => column.Name)];
        foreach (string? expression in new[] { filter.Value, filter.Min, filter.Max })
        {
            if (expression is null)
                continue;
            foreach (Token token in Lexer.Read(expression, "where"))
            {
                if (token.IsWord && banned.Contains(token.Text))
                {
                    Problem(item, system.Line, $"{system.Name}'s where value takes no entity or column name ({token.Text}); it is one key for the dispatch");
                    return;
                }
            }
        }
    }
}
