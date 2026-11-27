using System.Collections.Generic;

namespace Xanadu.Model.Docs;

/// <summary>One piece of a page, laid out down it in order.</summary>
public abstract record DocBlock;

/// <summary>
/// Running text. It wraps to the page; a newline starts a new line, two leave a gap.
/// </summary>
public sealed record DocText(string Text) : DocBlock;

/// <summary>
/// A shader running live on the page, by its stack's path (such as
/// <c>Assets/Shaders/Learn/fire</c>), drawn in a box of that many pixels.
/// </summary>
public sealed record DocShader(string Path, float Width, float Height) : DocBlock;

/// <summary>One step of a <see cref="DocWalkthrough"/>: what it says, and the stack the editor opens on it.</summary>
public sealed record DocStep(string Text, string Path);

/// <summary>
/// The shader editor on the page, open on one step at a time: a button per step opens
/// its stack, RESET puts the step's code back. Edits are tried live and never saved.
/// </summary>
public sealed record DocWalkthrough(IReadOnlyList<DocStep> Steps) : DocBlock;

/// <summary>
/// One page of the built-in docs: its title over its blocks. Built by adding
/// blocks in reading order:
/// <code>new DocPage("FIRE", "Fire").Text("…").Shader("Assets/Shaders/Learn/fire")</code>
/// </summary>
public sealed class DocPage(string name, string title)
{
    /// <summary>The size a shader gets when the page doesn't give one: 16:9.</summary>
    public const float ShaderWidth = 640, ShaderHeight = 360;

    private readonly List<DocBlock> _blocks = [];

    /// <summary>The page's tab label, when its chapter has several.</summary>
    public string Name => name;

    public string Title => title;

    public IReadOnlyList<DocBlock> Blocks => _blocks;

    public DocPage Text(string text) => Add(new DocText(text));

    public DocPage Shader(string path, float width = ShaderWidth, float height = ShaderHeight) =>
        Add(new DocShader(path, width, height));

    public DocPage Walkthrough(params DocStep[] steps) => Add(new DocWalkthrough(steps));

    public DocPage Add(DocBlock block)
    {
        _blocks.Add(block);
        return this;
    }
}

/// <summary>
/// A top tab of the docs: its pages, which get tabs of their own under it when there are several.
/// </summary>
public sealed record DocChapter(string Name, IReadOnlyList<DocPage> Pages);
