using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// An example's program: the module under <c>Assets/Shaders/Spine/manual</c>. The page shows it from its first declaration to
/// <see cref="Rest"/>, below which is what only sets it up. The number to drag is a uniform in what runs, so that dragging it
/// compiles nothing.
/// </summary>
internal sealed class ManualProgram
{
    public const string Folder = "Assets/Shaders/Spine/manual/", Dragged = "manualDragged";
    private const string Rest = "// The rest sets the example up.";

    private readonly string _label, _text;

    public ManualProgram(ManualExample example)
    {
        (_label, Drag) = ($"manual/{example.Name}.xs", example.Drag);
        _text = ShaderStacks.Store.Read(Folder + example.Name).Find(file => file.Name == _label)?.Text.ReplaceLineEndings("\n")
            ?? throw new InvalidOperationException($"The Manual's example {_label} is missing.");
        int rest = _text.IndexOf(Rest, StringComparison.Ordinal);
        Shown = Declarations(rest < 0 ? _text : _text[..rest]);
        Whole = string.Join('\n', Declarations(_text.Replace(Rest + "\n\n", "")));
        Usings = [.. _text.Split('\n').Where(line => line.StartsWith("using "))];
    }

    /// <summary>The lines the page shows.</summary>
    public string[] Shown { get; }

    /// <summary>All of it below its <see cref="Usings"/>, for a file of the reader's own.</summary>
    public string Whole { get; }

    public string[] Usings { get; }

    private static string[] Declarations(string text) => [.. text.Trim().Split('\n')
        .SkipWhile(line => line.Length == 0 || line.StartsWith("module ") || line.StartsWith("using ") || line.StartsWith("//"))];

    /// <summary>The number that can be dragged, as written; null for none.</summary>
    public string? Drag { get; }

    public float DragValue => Drag is null ? 0 : float.Parse(Drag, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Where the number is in a shown line, or -1.</summary>
    public int DragAt(string line) => Drag is not null && Number().Match(line) is { Success: true } match ? match.Index : -1;

    private Regex Number() => new($@"(?<![\w.]){Regex.Escape(Drag!)}(?![\w.])");

    public SpinePlan Compile()
    {
        string text = Drag is null ? _text : Number().Replace(_text, Dragged, 1) + $"\n[Default({Drag})] uniform float {Dragged};\n";
        return Compile(text);
    }

    /// <summary>What the compiler says about the program with <paramref name="mistake"/> in it; null when it says nothing.</summary>
    public string? Try(ManualMistake mistake)
    {
        if (!_text.Contains(mistake.From, StringComparison.Ordinal))
            return $"(nothing to change: no '{mistake.From}')";
        try
        {
            SpinePlan plan = Compile(_text.Replace(mistake.From, mistake.To));
            return plan.Warnings.Count == 0 ? null : string.Join('\n', plan.Warnings);
        }
        catch (Exception error)
        {
            return error.Message;
        }
    }

    private SpinePlan Compile(string text)
    {
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        return SpineBackend.CompileFrames(SpineModules.ResolveImports([(_label, text)], GamePaths.Full("Assets/Shaders/Spine")));
    }
}
