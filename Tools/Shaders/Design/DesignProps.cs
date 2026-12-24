using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A line of the properties panel: a section's heading (nothing else set), the widget's name or its words
/// (<paramref name="Kind"/> a text), a tag's switch, a component's (<paramref name="Field"/> null), or one of its fields.
/// </summary>
internal sealed record DesignLine(uint Kind, string Section, string Label, DesignPart? Part = null, DesignField? Field = null, DesignTag? Tag = null);

/// <summary>
/// The selected widget's properties, at the UI section's right: which lines it has, and what setting one does to its scene's
/// source and to the running game. The values are the game's own (<see cref="DesignView"/>), so what a prefab gives a widget
/// shows as well; what is set is written into the widget itself.
/// </summary>
/// <param name="textOf">A file's text as it is now.</param>
internal sealed class DesignProps(Func<string, string> textOf)
{
    /// <summary>A field left by a press on another widget is set after that one's lines are shown, so the last few are kept.</summary>
    private const int Kept = 4;

    private sealed record Shown(uint Number, string What, DesignRow Row, IReadOnlyList<DesignLine> Lines, DesignView View);

    private readonly List<Shown> _shown = [];
    private readonly DesignHeld _held = new();
    private uint _number;

    /// <summary>Undo and redo go by the game: what was set before no longer stands.</summary>
    public void Forget() => _held.Clear();

    /// <summary>Shows <paramref name="row"/> as the game has it. <paramref name="picked"/> is null while the game doesn't say: then the lines stay if they are its own.</summary>
    public void Show(IdePropsLink link, DesignRow? row, SpinePicked? picked, SpinePlan? plan, Vector2 within)
    {
        if (row?.Node is null)
            link.Rows = [];
        if (row?.Node is null || picked is null || plan is null)
        {
            if (_shown.LastOrDefault() is { } last && last.Row.Key != row?.Key)
                link.Rows = [];
            return;
        }

        var view = new DesignView(row.Key, picked, plan, _held, within);
        List<DesignLine> lines = [.. Lines(row, view).Take(IdePropsLink.Most)];
        string what = $"{row.File}/{row.Scene}/{row.Key}:{string.Join('|', lines.Select(l => $"{l.Kind}{l.Label}"))}";
        if (_shown.LastOrDefault()?.What != what)
            _shown.Add(new Shown(++_number, what, row, lines, view));
        else
            _shown[^1] = _shown[^1] with { Row = row, View = view };
        if (_shown.Count > Kept)
            _shown.RemoveAt(0);
        string[] sections = [.. lines.Select(l => l.Section).Distinct()];
        link.Number = _number;
        link.Rows = [.. lines.Select(l => RowOf(l, view, Array.IndexOf(DesignFields.Sections, l.Section) is >= 0 and int at ? at : DesignFields.Sections.Length + Array.IndexOf(sections, l.Section)))];
        link.Options = DesignFields.Options;
        (link.Texts[0], link.Texts[1]) = (row.Node.Name ?? "", view.Text);
    }

    /// <summary>What setting a line does, and what was set, which a drag goes on setting; null when there is nothing to do.</summary>
    public (DesignEdit Edit, string What)? Of(DesignAct act, IReadOnlyList<DesignRow> rows, Func<string, SceneNames> namesOf)
    {
        int place = (int)(act.A & 0xFFFF), lane = (int)(act.A >> 16);
        if (_shown.FirstOrDefault(s => s.Number == act.Before) is not { } shown || place >= shown.Lines.Count
            || rows.FirstOrDefault(r => r.File == shown.Row.File && r.Scene == shown.Row.Scene && r.Key == shown.Row.Key) is not { Node: { } node } row)
            return null;
        DesignLine line = shown.Lines[place];
        DesignView view = shown.View;
        SceneNames names = namesOf(row.File);
        string what = line.Part is { } p ? $"{p.Component}.{line.Field?.Name}" : line.Label;
        DesignEdit? edit = line switch
        {
            { Kind: IdePropRow.Text, Part: null } => act.At.Y == 0 || act.Text == (node.Name ?? "") ? null
                : Said(act.Text.Length > 0 ? $"{row.Label} is called {act.Text}" : $"{row.Label} has no name", [new NameWidget(row.Key, act.Text)]),
            { Kind: IdePropRow.Text } => act.Text == view.Text ? null : Worded(act.Text, null, []),
            { Tag: { } tag } => Tagged(tag, act.At.X != 0),
            { Part: { } part, Field: null } => Switched(part, act.At.X != 0),
            { Part: { } part, Field: { } field } => Set(part, field, Value(part, field)),
            _ => null,
        };
        return edit is null ? null : (edit, what);

        DesignEdit Said(string said, IReadOnlyList<SceneChange> changes, params DesignRowEdit[] edits) => new(row, said, row.Key, changes, edits);

        float[] Value(DesignPart part, DesignField field)
        {
            if (field.List is { } list)
                return list.Options[Math.Clamp((int)act.At.X, 0, list.Options.Length - 1)].Value;
            float[] value = [.. view.ValueOf(part, field)];
            value[Math.Min(lane, value.Length - 1)] = act.At.X / field.Scale;
            return value;
        }

        DesignEdit Tagged(DesignTag tag, bool on)
        {
            bool own = node.MemberOf(tag.Tag) is not null;
            if (!on && !own)
                return Said($"{tag.Label} comes with {DesignRow.Bare(node.Prefab)}: a scene can't take it off", []);
            return Said($"{row.Label}: {tag.Label.ToLowerInvariant()} {(on ? "on" : "off")}",
                [on ? new PutMember(row.Key, names.Written("ui." + tag.Tag)) : new DropMember(row.Key, tag.Tag)], view.Put(tag, on));
        }

        DesignEdit Switched(DesignPart part, bool on)
        {
            if (!on && (node.MemberOf(part.Component) is null || part.GivenBy.Any(view.IsA)))
                return Said($"{part.Switch} comes with {DesignRow.Bare(node.Prefab)}: a scene can't take it off", []);
            if (!on)
                return Said($"{row.Label}: {part.Switch!.ToLowerInvariant()} off", [new DropMember(row.Key, part.Component)], view.Put(part, false));
            // On, it changes nothing about how the widget looks, where that is what it is for.
            (DesignField Field, float[] Value)[] starts = [.. part.Fields.Select(f => (f, (part.Component, f.Name) switch
            {
                ("Position", "offset") => [view.Within.X, view.Within.Y],
                ("Grow", "weight") => [1f],
                ("Stack", "gap") => [8f],
                _ => f.Default,
            })).Where(f => !DesignField.Same(f.Item2, f.f.Default))];
            string code = Whole(part, part.Type, starts);
            return Said($"{row.Label}: {part.Switch!.ToLowerInvariant()} on", [.. SceneKits.Uses(code), new PutMember(row.Key, names.Written(code))],
                [view.Put(part, true), .. starts.Select(s => view.Set(part, s.Field, s.Value))]);
        }

        DesignEdit Set(DesignPart part, DesignField field, float[] value)
        {
            if (ReferenceEquals(part, DesignFields.Text))
                return Worded(view.Text, (field, value), [view.Set(part, field, value)]);
            bool kit = DesignFields.Parts.Contains(part);
            if ((kit ? part.Type : node.MemberOf(part.Component)?.Type ?? TypeIn(textOf(row.File), part)) is not { } type)
                return Said($"{part.Component} is of {part.Module}, which this file doesn't use", []);
            string code = field.Code(value), whole = Whole(part, type, [.. part.Fields.Select(f => (f, f == field ? value : view.ValueOf(part, f))).Where(f => f.f == field || !kit || !DesignField.Same(f.Item2, f.f.Default))]);
            string[] fields = [.. view.SlotOf(part)!.Fields.OrderBy(f => f.Value.Offset).Select(f => f.Key)];
            return Said($"{row.Label}: {field.Label.ToLowerInvariant()} {(kit ? "is " + Plain(code) : "set")}",
                [.. SceneKits.Uses(code), new SetArgument(row.Key, part.Component, fields, Array.IndexOf(fields, field.Name), names.Written(code), names.Written(whole))], view.Set(part, field, value));
        }

        // Whatever made the text in the source, one call makes it now.
        DesignEdit Worded(string words, (DesignField Field, float[] Value)? set, DesignRowEdit[] edits)
        {
            string Of(DesignField field) => field.Code(set is var (f, value) && f == field ? value : view.ValueOf(DesignFields.Text, field));
            string size = Of(DesignFields.Size), align = Of(DesignFields.TextAlign), face = Of(DesignFields.Face), tracking = Of(DesignFields.Tracking);
            string quoted = $"\"{words.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
            string code = (align, face, tracking) switch
            {
                ("text.TextCentre", "text.Sans", "0") => $"ui.buttonText({quoted}, {size})",
                ("text.TextLeft", "text.Sans", "0") => $"text.makeText({quoted}, {size})",
                (_, "text.Sans", "0") => $"text.makeText({quoted}, {size}, {align})",
                (_, _, "0") => $"text.makeText({quoted}, {size}, {align}, {face})",
                _ => $"text.makeText({quoted}, {size}, {align}, {face}, {tracking})",
            };
            return Said(set is null ? $"{row.Label} says {(words.Length > 0 ? words : "nothing")}" : $"{row.Label}: {set.Value.Field.Label.ToLowerInvariant()} set",
                [.. SceneKits.Uses(code[..code.IndexOf('(')] + code[(code.IndexOf('(') + 1 + quoted.Length)..]), new PutMember(row.Key, Written(code, quoted, names), "buttonText", "makeText", "Text")],
                [.. set is null ? view.SetText(words) : [], .. edits]);
        }
    }

    /// <summary>The names are the file's, the words as they were typed, whatever they look like.</summary>
    private static string Written(string code, string quoted, SceneNames names)
    {
        int at = code.IndexOf(quoted, StringComparison.Ordinal);
        return names.Written(code[..at]) + quoted + names.Written(code[(at + quoted.Length)..]);
    }

    private static string Plain(string code) => Regex.Replace(code, @"\b(theme\.Theme|icons\.Shape\.|ui\.|text\.|fields\.|float2)", "");

    private static string Whole(DesignPart part, string type, IReadOnlyList<(DesignField Field, float[] Value)> fields) =>
        fields.Count == 0 ? type : $"{type}({string.Join(", ", fields.Select(f => $"{f.Field.Name}: {f.Field.Code(f.Value)}"))})";

    /// <summary>What a file calls a component of the game's own; null when it doesn't use its module.</summary>
    private static string? TypeIn(string text, DesignPart part) =>
        Regex.IsMatch(text, $@"^\s*module\s+{Regex.Escape(part.Module)}\s*;", RegexOptions.Multiline) ? part.Component
        : SceneEdit.Prefix(text, part.Module) is { } prefix ? prefix + part.Component : null;

    private static IEnumerable<DesignLine> Lines(DesignRow row, DesignView view)
    {
        string kind = DesignRow.Bare(row.Node!.Prefab);
        yield return new(IdePropRow.Section, "", kind);
        yield return new(IdePropRow.Text, "", "Name");
        // Every widget has a Text; only those made to say something, or that do, have a use for it.
        bool says = view.Has(DesignFields.Text) && !view.Picked.Components.Any(c => DesignRow.Bare(c.Name) is "Number" or "RichText" or "Words")
            && (view.Text.Length > 0 || new[] { "Label", "Button", "CheckBox", "RadioButton", "Item", "TextField" }.Any(view.IsA));
        foreach (string section in DesignFields.Sections)
        {
            List<DesignLine> lines = [];
            if (section == DesignFields.Words && says)
                lines.Add(new(IdePropRow.Text, section, "Words", DesignFields.Text));
            if (section != DesignFields.Words || says)
                foreach (DesignPart part in DesignFields.Parts.Where(p => p.Section == section && view.SlotOf(p) is not null && (section != DesignFields.Inside || row.Container || view.Has(p))))
                    lines.AddRange(Of(part));
            if (section != DesignFields.Words || says)
                lines.AddRange(DesignFields.Tags.Where(t => t.Section == section && view.TagOf(t) is not null).Select(t => new DesignLine(IdePropRow.Toggle, section, t.Label, Tag: t)));
            if (lines.Count > 0)
                yield return new(IdePropRow.Section, section, section);
            foreach (DesignLine line in lines)
                yield return line;
        }

        foreach (DesignPart part in view.Picked.Components.Where(c => !SceneWriteBack.IsNumber(c.Name)).Select(c => Own(view, c.Name, c.Fields)).OfType<DesignPart>())
        {
            yield return new(IdePropRow.Section, part.Section, part.Section);
            foreach (DesignLine line in Of(part))
                yield return line;
        }

        IEnumerable<DesignLine> Of(DesignPart part)
        {
            if (part.Switch is { } name)
                yield return new(IdePropRow.Toggle, part.Section, name, part);
            if (view.Has(part))
                foreach (DesignField field in part.Fields)
                    yield return new(field.List is { } list ? list.Columns == 0 ? IdePropRow.Segments : IdePropRow.Choice : field.Bool ? IdePropRow.Toggle : IdePropRow.Numbers, part.Section, field.Label, part, field);
        }
    }

    /// <summary>A component of the game's own as the panel has it: its fields that are numbers.</summary>
    private static DesignPart? Own(DesignView view, string name, IReadOnlyList<SpinePickedField> fields)
    {
        if (view.Plan.Components.FirstOrDefault(c => c.Name == name) is not { Module: { } module } slot || module.Split('.')[0] is "ui" or "engine" or "render" or "ide")
            return null;
        // What isn't numbers, an entity or packed colours, reads as none anyone wrote.
        DesignField[] own = [.. fields.Where(f => slot.Fields[f.Name].Size is 4 or 8 or 12 or 16 && (f.Whole || f.Numbers.All(n => n == 0 || float.IsNormal(n))))
            .Select(f => new DesignField(f.Name, Spaced(f.Name), new float[f.Numbers.Length], f.Whole ? 0.05f : 0.01f, f.Whole && !f.Signed ? 0 : -1e30f, 1e30f, f.Whole ? 0 : 2))];
        return own.Length == 0 ? null : new DesignPart(DesignRow.Bare(name), module, DesignRow.Bare(name), null, [], own);
    }

    /// <summary><c>maxSpeed</c> as "Max speed".</summary>
    private static string Spaced(string name) => Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", m => " " + char.ToLowerInvariant(m.Value[0])) is var words ? char.ToUpperInvariant(words[0]) + words[1..] : name;

    private static IdePropRow RowOf(DesignLine line, DesignView view, int section)
    {
        var row = new IdePropRow { Label = line.Label, Kind = line.Kind, Count = (uint)section };
        if (line.Kind == IdePropRow.Text)
            return row with { Value = new Vector4(line.Part is null ? 0 : 1, 0, 0, 0) };
        if (line.Tag is { } tag)
            return row with { Value = new Vector4(view.Has(tag) ? 1 : 0, 0, 0, 0) };
        if (line.Part is not { } part)
            return row;
        if (line.Field is not { } field)
            return row with { Value = new Vector4(view.Has(part) ? 1 : 0, 0, 0, 0) };
        float[] value = view.ValueOf(part, field);
        if (field.List is { } list)
            return row with
            {
                Value = new Vector4(Array.FindIndex(list.Options, o => DesignField.Same(o.Value, value)), 0, 0, 0),
                First = DesignFields.FirstOf(list), Options = (uint)list.Options.Length, Detail = (ushort)list.Columns, Marks = (ushort)list.Marks,
            };
        float At(int i) => i < value.Length ? value[i] * field.Scale : 0;
        return row with
        {
            Value = new Vector4(At(0), At(1), At(2), At(3)), Count = (uint)value.Length, Step = field.Step, Minimum = field.Minimum, Maximum = field.Maximum, Detail = (ushort)field.Decimals,
        };
    }
}
