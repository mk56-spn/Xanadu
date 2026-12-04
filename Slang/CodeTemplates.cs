using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>Where a live template is offered.</summary>
public enum TemplateScope
{
    /// <summary>A function the host calls, at the top level, until the code declares it; its return type may be typed first.</summary>
    Entry,

    /// <summary>A statement inside a function's body.</summary>
    Body,

    /// <summary>A declaration at the top level.</summary>
    Top,
}

/// <summary>
/// A live template the editor offers when a line starts with its <see cref="Name"/>: Tab after the name, or picking it
/// from completion, writes <see cref="Body"/> in (its <c>$fields$</c> filled in turn, see <c>TextTemplate</c>).
/// <see cref="Header"/> is how the completion list shows it, <see cref="Doc"/> what hovering it says.
/// </summary>
public sealed record CodeTemplate(string Name, TemplateScope Scope, string Header, string Body, string? Doc = null);

/// <summary>The templates file as the IDE edits it: its text, written back as a whole, and the templates it holds.</summary>
public interface ICodeTemplateStore
{
    /// <summary>The file's game path, for naming its tab.</summary>
    string Path { get; }

    /// <summary>The file's text; empty when there is none.</summary>
    string Text();

    /// <summary>Writes the file; null, or why the disk refused.</summary>
    string? Write(string text);

    /// <summary>The templates the file holds, and what in it could not be read (by line).</summary>
    (IReadOnlyList<CodeTemplate> Templates, IReadOnlyList<string> Problems) Read();
}

/// <summary>
/// The live templates completion offers. Storage provides the file (<c>GameFiles.Install</c>); with none installed
/// there are none. <see cref="Reload"/> after the file is written; <see cref="Version"/> moves when the list does.
/// </summary>
public static class CodeTemplates
{
    private static ICodeTemplateStore? _store;
    private static IReadOnlyList<CodeTemplate>? _all;

    public static ICodeTemplateStore? Store => _store;

    public static void Use(ICodeTemplateStore? store)
    {
        _store = store;
        _all = null;
        Version++;
    }

    public static int Version { get; private set; }

    /// <summary>Every template, read from the store the first time it is asked for.</summary>
    public static IReadOnlyList<CodeTemplate> All => _all ??= _store?.Read().Templates ?? [];

    /// <summary>Reads the file again; what could not be read in it.</summary>
    public static IReadOnlyList<string> Reload()
    {
        (IReadOnlyList<CodeTemplate> templates, IReadOnlyList<string> problems) = _store?.Read() ?? ([], []);
        _all = templates;
        Version++;
        return problems;
    }
}
