using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every place of the name the caret rests on, lit behind the text as Rider does (the places Alt+F7 lists, this file's):
/// reads in one colour, where it is declared or given a value in another. Found again only when the text or the caret
/// moved, from the editor's background analysis of the text as it is (none until it lands); off while selecting.
/// </summary>
internal sealed class CaretUsages
{
    private (TextBuffer Buffer, int Version, int Line, int Column)? _from;
    private readonly List<TextSpan> _spans = [];

    public void Prepare(TextBuffer buffer, List<TextSpan> lit, XSlang.Names? names)
    {
        if (buffer.HasSelection)
            return;
        if (names is null)
        {
            _from = null; // found again once the reading of this text lands
            _spans.Clear();
        }
        else if (_from != (buffer, buffer.Version, buffer.Line, buffer.Column))
        {
            _from = (buffer, buffer.Version, buffer.Line, buffer.Column);
            _spans.Clear();
            var found = SlangUsages.Find(names, 0, buffer.Line, buffer.Column)
                ?? (buffer.Column > 0 ? SlangUsages.Find(names, 0, buffer.Line, buffer.Column - 1) : null);
            if (found is var (name, places))
            {
                foreach (SymbolUsage place in places.Where(place => place.File == 0))
                {
                    bool written = place.IsDeclaration || Assigned(buffer.Lines[place.Line], place.Column + name.Length);
                    _spans.Add(new TextSpan(place.Line, place.Column, name.Length, written ? UiCodeRole.WriteUsage : UiCodeRole.Usage));
                }
            }
        }

        lit.AddRange(_spans);
    }

    public void Forget() => _from = null;

    /// <summary>Whether what follows a name gives it a value: <c>=</c> (not <c>==</c>), <c>+=</c> and the rest, <c>++</c>, <c>--</c>.</summary>
    private static bool Assigned(string line, int after)
    {
        int i = after;
        while (i < line.Length && line[i] is ' ' or '\t')
            i++;
        if (i + 1 < line.Length && line[i] is '+' or '-' && line[i + 1] == line[i])
            return true;
        if (i < line.Length && line[i] is '+' or '-' or '*' or '/' or '%' or '|' or '&' or '^')
            i++;
        else if (i + 2 < line.Length && line[i] is '<' or '>' && line[i + 1] == line[i])
            i += 2;
        return i < line.Length && line[i] == '=' && (i + 1 >= line.Length || line[i + 1] != '=');
    }
}
