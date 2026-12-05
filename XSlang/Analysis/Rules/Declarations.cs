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

/// <summary>Rule: <c>[History(x)] image</c> names an image.</summary>
internal sealed class HistoryNamesAnImage : Rule<Kind.Image, ImageItem>
{
    protected override void Check(ImageItem image, Entity item)
    {
        if (image.Previous is { } source && Declared(source) is not ImageItem)
            Problem(item, image.Line, $"[History] names an image, and {source} isn't one");
    }
}
