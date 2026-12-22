using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using XSlang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What following a name asks for: what it means (its usages, on a declaration), the type of the value it is, or its usages.</summary>
internal enum Following { Declaration, Type, Usages }

/// <summary>What <see cref="CodeNavigation"/> asks of its view.</summary>
/// <param name="Open">Shows a place, recording where the caret was.</param>
/// <param name="Texts">The session's texts being edited, by their files' paths.</param>
internal readonly record struct NavigationParts(Action<CodePlace> Open, Func<Dictionary<string, string>> Texts, Action<string> Notify);

/// <summary>
/// Following a name (Ctrl+click, a middle click, Ctrl+B; Ctrl+Shift+B to its type; Alt+F7 to its usages). A request waits until
/// the text as it is has been read (<see cref="EditorAnalysis"/>), and is answered after the UI's systems, as a jump may open a
/// tab. One target is gone to, several are listed to choose from; a name with none says so. Usages are looked for off the
/// frame in every file that can name the declaration (<see cref="SpineUsages"/>).
/// </summary>
internal sealed class CodeNavigation(NameTargets targets, UsagesPopup popup, NavigationParts parts)
{
    private readonly record struct Caret(TextBuffer Buffer, int Version, int Line, int Column)
    {
        public static Caret Of(TextBuffer buffer) => new(buffer, buffer.Version, buffer.Line, buffer.Column);
    }

    /// <summary>A search of the project under way: what was found in the texts at hand, and whether a lone use is gone to.</summary>
    private sealed record Search(Caret From, string Name, List<UsageEntry> Here, Task<List<ProjectUse>> Elsewhere, bool Direct);

    private (Caret From, Following What)? _asked;
    private Search? _search;
    private CodePlace? _jump;

    /// <summary>Asks to follow the name at the caret; false when no name is there.</summary>
    public bool Ask(TextBuffer buffer, Following what)
    {
        string line = buffer.Lines[buffer.Line];
        if (!(buffer.Column < line.Length && IsWord(line[buffer.Column]) || buffer.Column > 0 && IsWord(line[buffer.Column - 1])))
            return false;
        _asked = (Caret.Of(buffer), what);
        _search = null;
        return true;

        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    /// <summary>Goes to a place picked from a list.</summary>
    public void Jump(CodePlace place) => _jump = place;

    /// <summary>Drops what was asked: another text is shown.</summary>
    public void Forget() => (_asked, _search) = (null, null);

    /// <summary>Once a frame, after the UI's systems: answers what was asked once it can be.</summary>
    public void Follow(TextBuffer buffer)
    {
        if (_jump is { } place)
        {
            _jump = null;
            parts.Open(place);
            return;
        }

        if (_asked is var (from, what))
        {
            if (from != Caret.Of(buffer))
                _asked = null;
            else if (targets.Analysis.NamesFor(buffer) is { } names)
            {
                _asked = null;
                Answer(names, buffer, what);
            }
        }

        if (_search is { } search && (search.From != Caret.Of(buffer) || search.Elsewhere.IsCompleted))
        {
            _search = null;
            if (search.From == Caret.Of(buffer))
                Found(search, buffer);
        }
    }

    private void Answer(Names names, TextBuffer buffer, Following what)
    {
        if (targets.At(buffer, buffer.Line, buffer.Column) is not var (name, places))
            return;
        if (what == Following.Type)
        {
            if (names.TypeAt(0, buffer.Line, buffer.Column) is { } type)
                parts.Open(targets.PlaceOf(type));
            else
                parts.Notify($"{name.Name} has no type declared in the code");
        }
        else if (what == Following.Usages || name.Declares)
            Usages(names, buffer, name, direct: what == Following.Declaration);
        else if (places is [var only])
            parts.Open(only);
        else if (places.Count > 1)
            popup.Show($"Declarations of {name.Name}", "place", [.. places.Select((place, k) =>
                new UsageEntry(place, NameTargets.LabelOf(place), k < name.Targets.Count ? targets.LineAt(name.Targets[k]) : LineOf(place), true))], buffer);
        else
            parts.Notify(targets.Analysis.Words.UnknownAt(name.At.Line, name.At.Column) is null
                ? $"{name.Name} is built in: it has no source to go to" : $"Nothing declares {name.Name}");
    }

    /// <summary>The uses of what a name means: those in the texts at hand now, then the rest of the project's off the frame.</summary>
    private void Usages(Names names, TextBuffer buffer, Definition name, bool direct)
    {
        if (name.Targets.Count == 0)
        {
            Show(name.Name, buffer, [.. names.Undeclared(0, buffer.Line, buffer.Column).Where(AtHand).Select(place => Entry(place, false, true))], direct);
            return;
        }

        Place declared = name.Targets[0];
        List<UsageEntry> here = [Entry(declared, true, true), .. names.UsesOf(declared).Where(use => AtHand(use.At)).Select(use => Entry(use.At, false, use.Sure))];
        CodePlace at = targets.PlaceOf(declared);
        if ((at.Path ?? (at.Text.IsNull ? null : Texts.PathOf(at.Text))) is not { } path || !SpineSources.Holds(path))
        {
            Show(name.Name, buffer, here, direct);
            return;
        }

        Dictionary<string, string> open = parts.Texts();
        HashSet<string> read = [.. targets.Analysis.Others.Append(targets.PlaceOf(new Place(0, 0, 0)).Text).Select(Texts.PathOf).OfType<string>()];
        string word = names.NameAt(declared.File, declared.Line, declared.Column)!;
        _search = new Search(Caret.Of(buffer), name.Name, here,
            Task.Run(() => SpineUsages.Find(path, declared.Line, declared.Column, word, SpineSources.Root, open, read)), direct);
    }

    private void Found(Search search, TextBuffer buffer)
    {
        if (search.Elsewhere.Exception is { } failed)
        {
            parts.Notify($"The usages of {search.Name} couldn't be read: {failed.GetBaseException().Message}");
            return;
        }

        Show(search.Name, buffer, [.. search.Here, .. search.Elsewhere.Result.Select(use =>
            new UsageEntry(new CodePlace(default, use.Path, use.Line, use.Column), CodePlace.LabelOf(use.Path), use.Preview, false, use.Sure))], search.Direct);
    }

    private void Show(string name, TextBuffer buffer, List<UsageEntry> found, bool direct)
    {
        List<UsageEntry> uses = found.FindAll(entry => !entry.IsDeclaration);
        if (uses.Count == 0)
            parts.Notify($"Nothing uses {name}");
        else if (direct && uses.Count == 1)
            parts.Open(uses[0].At);
        else
            popup.Show($"Usages of {name}", "usage", found, buffer);
    }

    /// <summary>Whether a place is in a text read whole: a module's outline has some of its uses, and the project's search all.</summary>
    private bool AtHand(Place place) => place.File <= targets.Analysis.Others.Count && (place.File == 0 || targets.Analysis.XSlang);

    private UsageEntry Entry(Place place, bool declares, bool sure)
    {
        CodePlace at = targets.PlaceOf(place);
        return new UsageEntry(at, NameTargets.LabelOf(at), targets.LineAt(place), declares, sure);
    }

    /// <summary>The line a place in a library file is on.</summary>
    private static string LineOf(CodePlace place) => place.Path is { } path && File.Exists(path) ? File.ReadLines(path).ElementAtOrDefault(place.Line)?.Trim() ?? "" : "";
}
