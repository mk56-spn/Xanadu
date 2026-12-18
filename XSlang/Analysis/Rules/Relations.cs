using System.Linq;
using Friflo.Engine.ECS;

namespace XSlang;

// Lint, relations (Docs/xslang/spine.md §9.4f).

/// <summary>Rule: a relation's key names one of its fields, a 32-bit whole number or an <c>Entity</c>.</summary>
internal sealed class RelationKeyIsAField : Rule<Kind.Relation, RelationItem>
{
    protected override void Check(RelationItem relation, Entity item)
    {
        string body = relation.Body.Of(item.Parent.GetComponent<SourceText>().Value);
        if (RelationKeys.TypeOf(body, relation.Key) is not { } type)
            Problem(item, relation.Line, $"relation {relation.Name} is keyed by {relation.Key}, which isn't one of its fields");
        else if (!RelationKeys.Fits(type))
            Problem(item, relation.Line, $"relation {relation.Name}'s key {relation.Key} is a {type}; a key is one 32-bit whole number (uint, int, an enum) or an Entity");
    }
}

/// <summary>Rule: <c>each relation r of Relation</c> names a declared relation.</summary>
internal sealed class EachRelationNamesARelation : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is RelationDomain domain && !DeclaresRelation(domain.Type))
            Problem(item, system.Line, $"{system.Name} runs over relations of {domain.Type}, which isn't a relation; declare it with relation {domain.Type} by key {{ … }}");
    }

    private bool DeclaresRelation(string name) =>
        Query.Store.ComponentIndex<Named, string>()[name].Any(named => named.HasComponent<Parsed>() && named.GetComponent<Parsed>().Item is RelationItem);
}
