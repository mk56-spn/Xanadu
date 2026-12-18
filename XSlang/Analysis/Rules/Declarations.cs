using Friflo.Engine.ECS;

namespace XSlang;

// Lint, what a stack declares.

/// <summary>Rule: a list, image, resource, inbox, outbox, block or query is declared once in the stack.</summary>
internal sealed class DeclaredOnce : Rule<Declaration>
{
    protected override void Check(Declaration declared, Entity item)
    {
        if (!ReferenceEquals(Declared(declared.Name), declared))
            Problem(item, declared.Line, $"{declared.Name} is declared twice");
    }
}

/// <summary>Rule: a declared event doesn't use a built-in change event's name (<c>Spawned</c>, <c>Added</c>, …).</summary>
internal sealed class EventNamesAreNotChangeEvents : Rule<Kind.Event, EventItem>
{
    protected override void Check(EventItem evt, Entity item)
    {
        if (ChangeEvents.KindOf(evt.Name) is not null)
            Problem(item, evt.Line, $"{evt.Name} is the name of a built-in change event; pick another name for event {evt.Name} {{ … }}");
    }
}

/// <summary>Rule: <c>[History(x)] image</c> names an image.</summary>
internal sealed class HistoryNamesAnImage : Rule<Kind.Image, ImageItem>
{
    protected override void Check(ImageItem image, Entity item)
    {
        if (image.Previous is { } source && Declared(source) is not ImageItem)
            Problem(item, image.Line, $"[History] names an image, and {source} isn't one");
    }
}
