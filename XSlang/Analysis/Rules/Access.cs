using Friflo.Engine.ECS;

namespace XSlang;

// Lint, what a system says it touches (grammar.md §3, "Order comes from data").

/// <summary>Rule: every name after <c>reads</c> or <c>writes</c> is a list, image, resource, block or query of the stack.</summary>
internal sealed class AccessNamesADeclaration : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Reads.Concat(system.Writes).FirstOrDefault(name => Declared(name) is null) is { } missing)
            Problem(item, system.Line, $"{system.Name} reads or writes {missing}, which isn't a list, image, resource, block or query of the stack");
    }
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
        if (system.Own is { } own && Declared(own) is null)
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

/// <summary>
/// Rule: every list, image, resource, block or query a system's body names, itself or through the plain functions and
/// structs it calls, is its own (its rows, its pixels, its query) or said in its <c>reads</c> or <c>writes</c>.
/// </summary>
internal sealed class BodyNamesWhatItSays : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        HashSet<string> said = [.. system.Reads, .. system.Writes];
        if (system.Own is { } mine)
            said.Add(mine);
        if (system.Domain is EntityDomain { Query: { } listed })
            said.Add(listed);
        foreach (string name in Reached(system, item))
        {
            if (!said.Contains(name) && !Checks.IsReserved(name))
            {
                Problem(item, system.Line, $"{system.Name} uses {name} without saying so: add reads {name} (or writes {name}) to its header");
                return;
            }
        }
    }

    /// <summary>
    /// The declarations a system reaches, by name, in the order met: what the words of its body mean (and its count's),
    /// and what the words of every plain function or struct they mean do, all the way down.
    /// </summary>
    private List<string> Reached(SystemItem system, Entity item)
    {
        List<string> reached = [];
        if (system.Domain is IndexDomain counted)
            reached.AddRange(Lexer.Read(counted.Count + " " + counted.Most, "count").Where(token => token.IsWord)
                .Select(token => token.Text).Where(name => Declared(name) is not null));
        HashSet<Entity> followed = [];
        Queue<(Entity File, Span At)> left = new([(item.Parent, system.Body)]);
        while (left.TryDequeue(out var next))
        {
            foreach (Entity word in Analysis.Words(next.File))
            {
                Token token = word.GetComponent<Lexeme>().Token;
                if (token.Start < next.At.Start || token.End > next.At.End || !word.HasComponent<Means>())
                    continue;
                Entity meant = word.GetComponent<Means>().Target;
                if (!meant.HasComponent<Parsed>())
                    continue; // a local, a parameter, a field
                Item target = meant.GetComponent<Parsed>().Item;
                if (target is Declaration declared && !reached.Contains(declared.Name))
                    reached.Add(declared.Name);
                else if (target is SlangItem plain && followed.Add(meant))
                    left.Enqueue((meant.Parent, plain.At));
            }
        }

        return reached;
    }
}
