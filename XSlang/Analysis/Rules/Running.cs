using Friflo.Engine.ECS;
using System.Linq;

namespace XSlang;

// Lint, how a system is run (grammar.md §3).

/// <summary>Rule: <c>launched by c</c> names a <c>block Commands</c> of the stack.</summary>
internal sealed class LaunchedByCommands : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.LaunchedBy is { } named && Declared(named) is not BlockItem { Type: "Commands" })
            Problem(item, system.Line, $"{system.Name} is launched by {named}, which isn't a block Commands of the stack");
    }
}

/// <summary>Rule: a system the GPU picks (<c>launched by</c>) takes no repeat or when, and isn't a draw or a world system.</summary>
internal sealed class PickedSystemsArePlain : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.LaunchedBy is { } commands && (system.Repeat is not null || system.When is not null || system.Draws || system.Group is not null))
            Problem(item, system.Line,
                $"{system.Name} is launched by {commands}: the GPU picks it, so it takes no repeat or when, and picked draws and world systems aren't built");
    }
}

/// <summary>Rule: <c>repeat</c> is for Doll 1 systems (a round is another dispatch), not draws.</summary>
internal sealed class RepeatIsOverNumbers : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Repeat is not null && (system.Domain is not (OnceDomain or IndexDomain or PixelDomain or GroupsDomain or EntityDomain) || system.Draws || system.Group is not null))
            Problem(item, system.Line,
                $"{system.Name} repeats, which is built for Doll 1 systems (once, groups, each entity, each i < n, each pixel), not draws");
    }
}

/// <summary>Rule: <c>each k given by host</c> counts a draw's copies; a system counts its threads with <c>each i &lt; n</c>.</summary>
internal sealed class HostCopiesAreDraws : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is HostCopiesDomain && !system.Draws)
            Problem(item, system.Line,
                $"{system.Name}'s copies are given by the host, which is for draws: count a system's threads with each i < n");
    }
}

/// <summary>Rule: a draw's copies are <c>each i &lt; n</c>, never <c>in n groups of k</c>.</summary>
internal sealed class GroupsDontDraw : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is IndexDomain { Groups: true } && system.Draws)
            Problem(item, system.Line, $"{system.Name} draws: its copies are each i < n, not groups");
    }
}

// Lint, what a body holds (grammar.md §4, §5).

/// <summary>Rule: only a Doll 1 compute system emits events; a fragment, geometry, corner or draw system can't.</summary>
internal sealed class EmitOnlyInDoll1 : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        bool doll1 = system.Domain is not (FragmentDomain or MeshletDomain or CornerDomain or PointGridDomain or HostCopiesDomain) && !system.Draws;
        if (doll1)
            return;
        foreach (Statement statement in system.Statements)
            if (statement.Kind == StatementKind.Emit)
                Problem(item, statement.Line, $"{system.Name} emits an event, which only a Doll 1 compute system can do (not a fragment, geometry, corner system or draw)");
    }
}

/// <summary>
/// Rule: <c>emit Event(…)</c> names a declared event, <c>each event h of Event</c> names one too, and a built-in change
/// event watches a declared component or tag of the right kind.
/// </summary>
internal sealed class EmitNamesAnEvent : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is EventDomain domain && !DeclaresEvent(domain.Type))
            Problem(item, system.Line, $"{system.Name} runs over events of {domain.Type}, which isn't an event; declare it with event {domain.Type} {{ … }}");
        if (system.Domain is ChangeEventDomain change)
            CheckChange(system, item, change);
        Statement[] emits = [.. system.Statements.Where(statement => statement.Kind == StatementKind.Emit)];
        if (emits.Length == 0)
            return;
        Token[] tokens = [.. Analysis.Words(item.Parent).Select(word => word.GetComponent<Lexeme>().Token)];
        foreach (Statement emit in emits)
        {
            int k = Array.FindIndex(tokens, token => token.Start == emit.At.Start);
            if (k < 0 || k + 1 >= tokens.Length || !tokens[k + 1].IsWord)
                continue;
            string name = tokens[k + 1].Text;
            if (ChangeEvents.KindOf(name) is not null)
                Problem(item, emit.Line, $"{system.Name} emits {name}, which is a built-in change event the command playback raises; a system can't emit it");
            else if (!DeclaresEvent(name))
                Problem(item, emit.Line, $"{system.Name} emits {name}, which isn't an event; declare it with event {name} {{ … }}");
        }
    }

    private void CheckChange(SystemItem system, Entity item, ChangeEventDomain change)
    {
        if (change.Subject is not { } subject)
            return;
        if (ChangeEvents.IsRelation(change.Kind))
        {
            if (DeclaresRelation(subject))
                return;
            Problem(item, system.Line, DeclaresComponent(subject) || DeclaresTag(subject)
                ? $"{system.Name} watches {change.Kind}<{subject}>, but {subject} isn't a relation (it's a component or tag)"
                : $"{system.Name} watches {change.Kind}<{subject}>, but {subject} isn't a relation");
            return;
        }
        if (change.Kind is ChangeEventKind.Added or ChangeEventKind.Removed)
        {
            if (DeclaresComponent(subject))
                return;
            string counterpart = change.Kind == ChangeEventKind.Added ? "TagAdded" : "TagRemoved";
            Problem(item, system.Line, DeclaresTag(subject)
                ? $"{system.Name} watches {change.Kind}<{subject}>, but {subject} is a tag; write {counterpart}<{subject}>"
                : DeclaresRelation(subject)
                    ? $"{system.Name} watches {change.Kind}<{subject}>, but {subject} is a relation; write Relation{(change.Kind == ChangeEventKind.Added ? "Added" : "Removed")}<{subject}>"
                    : $"{system.Name} watches {change.Kind}<{subject}>, but {subject} isn't a component");
        }
        else
        {
            if (DeclaresTag(subject))
                return;
            string counterpart = change.Kind == ChangeEventKind.TagAdded ? "Added" : "Removed";
            Problem(item, system.Line, DeclaresComponent(subject)
                ? $"{system.Name} watches {change.Kind}<{subject}>, but {subject} is a component; write {counterpart}<{subject}>"
                : DeclaresRelation(subject)
                    ? $"{system.Name} watches {change.Kind}<{subject}>, but {subject} is a relation; write RelationAdded<{subject}> or RelationRemoved<{subject}>"
                    : $"{system.Name} watches {change.Kind}<{subject}>, but {subject} isn't a tag");
        }
    }

    private bool DeclaresRelation(string name) =>
        Query.Store.ComponentIndex<Named, string>()[name].Any(named => named.HasComponent<Parsed>() && named.GetComponent<Parsed>().Item is RelationItem);
}

/// <summary>Rule: <c>merge</c> sits inside an <c>each fragment</c> block.</summary>
internal sealed class MergeInAFragment : SystemRule
{
    protected override void Check(SystemItem system, Entity item)
    {
        if (system.Domain is FragmentDomain)
            return;
        Token[] tokens = [.. Analysis.Words(item.Parent).Select(word => word.GetComponent<Lexeme>().Token)];
        Span[] fragments = [.. system.Statements.Where(statement => statement.Kind == StatementKind.Fragment)
            .Select(fragment => Block(tokens, fragment))];
        foreach (Statement merge in system.Statements.Where(statement => statement.Kind == StatementKind.Merge))
        {
            if (!fragments.Any(block => block.Start <= merge.At.Start && merge.At.End <= block.End))
                Problem(item, merge.Line, "merge hands a fragment to the merger, so it belongs in an each fragment block");
        }
    }

    /// <summary>From an <c>each fragment</c> to the end of the block after it.</summary>
    private static Span Block(Token[] tokens, Statement fragment)
    {
        int k = 0;
        while (k < tokens.Length && tokens[k].Start < fragment.At.Start)
            k++;
        while (k < tokens.Length && !tokens[k].Is("{"))
            k++;
        int depth = 0;
        for (int at = k; at < tokens.Length; at++)
        {
            depth += tokens[at].Is("{") ? 1 : tokens[at].Is("}") ? -1 : 0;
            if (depth == 0)
                return new Span(fragment.At.Start, tokens[at].Start);
        }

        return new Span(fragment.At.Start, int.MaxValue);
    }
}
