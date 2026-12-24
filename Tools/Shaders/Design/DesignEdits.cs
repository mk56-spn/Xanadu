using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>What an act came to: the file's new text (null: left alone), the entity to select in it, and what to say.</summary>
internal readonly record struct DesignEdit(Entity File, string? Text, string Scene, int Number, string Said);

/// <summary>
/// What the UI section's acts do to a scene's source (<see cref="SceneEdit"/>). A widget in a container that lines up its
/// widgets has a place among them; at a scene's top, or in a container that doesn't, it has a <c>Position</c>.
/// </summary>
/// <param name="widgetOf">What the running game says of a row; null while it doesn't show it.</param>
internal sealed class DesignEdits(IReadOnlyList<DesignRow> rows, Func<DesignRow, SceneWidget?> widgetOf)
{
    public DesignEdit? Of(DesignAct act, DesignRow? row) => act.Act switch
    {
        DesignAct.Add => AddBeside(row ?? rows[0], act.A),
        DesignAct.AddAt => Add(row ?? rows[0], BeforeOf(act), act.A, act.At),
        _ when row is null => null,
        _ when row.Node is null => new DesignEdit(row.File, null, row.Scene, -1, "That is the scene itself: select a widget in it"),
        DesignAct.Drop => Drop(row, act.A < rows.Count ? rows[(int)act.A] : SceneOf(row), BeforeOf(act), act.At),
        DesignAct.Resize => Resize(row, act.A, act.At),
        DesignAct.MoveUp or DesignAct.MoveDown => Shift(row, act.Act == DesignAct.MoveDown),
        DesignAct.Copy => Copy(row),
        DesignAct.Delete => Done(row, SceneEdit.Remove(TextOf(row), row.Scene, row.Number), $"{row.Label} deleted"),
        _ => null,
    };

    private int BeforeOf(DesignAct act) => act.Before < rows.Count ? rows[(int)act.Before].Number : -1;
    private DesignRow SceneOf(DesignRow row) => row.Node is null ? row : SceneOf(rows[row.Parent]);
    private int DepthOf(DesignRow row) => row.Node is null ? 0 : 1 + DepthOf(rows[row.Parent]);
    private static string TextOf(DesignRow row) => Texts.Buffer(row.File).Text;

    /// <summary>Whether a container lines its widgets up; one the game doesn't show is taken to, as every one added here does.</summary>
    private bool Stacks(DesignRow container) => container.Node is not null && (widgetOf(container)?.Stacked ?? true);

    private static DesignPalette PaletteOf(string text) => new(SceneEdit.Prefix(text, "ui.ui2d") ?? "", SceneEdit.Prefix(text, "ui.theme") ?? "");

    /// <summary>A click adds inside the selected container, or right after a selected widget that can't hold any.</summary>
    private DesignEdit AddBeside(DesignRow selected, uint what)
    {
        DesignRow into = selected.Container ? selected : rows[selected.Parent];
        int next = selected.Container ? -1 : NextOf(selected);
        // At the top each new one is a step down from the last, so none hides another.
        float step = 48f * (rows.Count(r => r.Parent == rows.ToList().IndexOf(into)) % 8);
        return Add(into, next, what, into.Node is null ? new Vector2(160f + step, 120f + step) : new Vector2(16f + step, 16f + step));
    }

    private DesignEdit Add(DesignRow into, int before, uint what, Vector2 at)
    {
        string text = WithTheme(TextOf(into), out string? refused);
        if (refused is not null)
            return new DesignEdit(into.File, null, into.Scene, into.Number, refused);
        DesignPalette palette = PaletteOf(text);
        SceneEdited edit = SceneEdit.Insert(text, into.Scene, into.Number, before, palette.Widget(what, DepthOf(into)));
        if (!Stacks(into) && edit.Text is not null)
            edit = SceneEdit.Put(edit.Text, into.Scene, edit.Number, palette.Position(at));
        return Done(into, edit, $"{DesignPalette.NameOf(what)} added to {into.Label}");
    }

    private DesignEdit Drop(DesignRow row, DesignRow into, int before, Vector2 at)
    {
        string text = TextOf(row);
        DesignPalette palette = PaletteOf(text);
        bool stays = ReferenceEquals(rows[row.Parent], into) && (into.Node is null || !Stacks(into) || widgetOf(row) is { Free: true });
        if (stays)
            return Done(row, SceneEdit.Put(text, row.Scene, row.Number, palette.Position(at)), $"{row.Label} moved to {SceneEdit.Written(at.X)}, {SceneEdit.Written(at.Y)}");
        if (into.File != row.File || into.Scene != row.Scene)
            return new DesignEdit(row.File, null, row.Scene, row.Number, $"{into.Label} is in another scene");
        if (before == row.Number || before < 0 && ReferenceEquals(rows[row.Parent], into) && NextOf(row) < 0 || before >= 0 && before == NextOf(row))
            return new DesignEdit(row.File, null, row.Scene, row.Number, $"{row.Label} is there already");
        SceneEdited edit = SceneEdit.Move(text, row.Scene, row.Number, into.Number, before);
        if (edit.Text is { } moved)
            edit = Stacks(into) ? SceneEdit.Drop(moved, row.Scene, edit.Number, "Position") : SceneEdit.Put(moved, row.Scene, edit.Number, palette.Position(at));
        return Done(row, edit, $"{row.Label} moved into {into.Label}");
    }

    /// <summary>Sets the least size of the sides moved; the other keeps its own, which a container may have stretched.</summary>
    private DesignEdit Resize(DesignRow row, uint sides, Vector2 size)
    {
        Vector2 was = widgetOf(row)?.MinSize ?? default;
        size = new Vector2((sides & 1) != 0 ? size.X : was.X, (sides & 2) != 0 ? size.Y : was.Y);
        string text = TextOf(row), said = $"{row.Label} is at least {SceneEdit.Written(size.X)} x {SceneEdit.Written(size.Y)}";
        if (SceneEdit.MemberOf(row.Node!, "Box") is not null)
        {
            // Only the size's numbers change, so its padding stays as it is written.
            SceneWrite write = SceneSource.Set(text, row.Scene, row.Number, row.Block.Shape, "Box", ["minSize", "padding"], 0, [size.X, size.Y]);
            if (write.Text is not null)
                return new DesignEdit(row.File, write.Text, row.Scene, row.Number, said);
        }
        return Done(row, SceneEdit.Put(text, row.Scene, row.Number, PaletteOf(text).Box(size, widgetOf(row)?.Padding ?? default)), said);
    }

    private DesignEdit Shift(DesignRow row, bool down)
    {
        List<DesignRow> siblings = [.. rows.Where(r => r.Parent == row.Parent)];
        int at = siblings.IndexOf(row), to = down ? at + 2 : at - 1;
        if (to < 0 || to > siblings.Count)
            return new DesignEdit(row.File, null, row.Scene, row.Number, $"{row.Label} is {(down ? "last" : "first")} already");
        SceneEdited edit = SceneEdit.Move(TextOf(row), row.Scene, row.Number, rows[row.Parent].Number, to < siblings.Count ? siblings[to].Number : -1);
        return Done(row, edit, $"{row.Label} moved {(down ? "down" : "up")}");
    }

    private DesignEdit Copy(DesignRow row)
    {
        SceneEdited edit = SceneEdit.Duplicate(TextOf(row), row.Scene, row.Number);
        // A copy placed by a Position would lie exactly over the one it was made from.
        if (edit.Text is { } text && widgetOf(row) is { Free: true } widget)
        {
            Vector2 origin = rows[row.Parent] is { Node: not null } parent && widgetOf(parent) is { } around ? new Vector2(around.Rect.X, around.Rect.Y) : default;
            edit = SceneEdit.Put(text, row.Scene, edit.Number, PaletteOf(text).Position(new Vector2(widget.Rect.X + 32f, widget.Rect.Y + 32f) - origin));
        }
        return Done(row, edit, $"{row.Label} copied");
    }

    /// <summary>The number of the widget after <paramref name="row"/> in its container; -1 for the last.</summary>
    private int NextOf(DesignRow row) => rows.SkipWhile(r => !ReferenceEquals(r, row)).Skip(1).FirstOrDefault(r => r.Parent == row.Parent)?.Number ?? -1;

    private static DesignEdit Done(DesignRow row, SceneEdited edit, string said) =>
        new(row.File, edit.Text, row.Scene, edit.Text is null ? row.Number : edit.Number, edit.Refused ?? said);

    /// <summary>The text with <c>ui.theme</c> in use, for the colours of what is added; refused when it doesn't use <c>ui.ui2d</c>.</summary>
    private static string WithTheme(string text, out string? refused)
    {
        refused = SceneEdit.Prefix(text, "ui.ui2d") is null ? "This file doesn't use ui.ui2d, whose widgets are added here" : null;
        return refused is not null || SceneEdit.Prefix(text, "ui.theme") is not null ? text
            : new Regex(@"^([ \t]*using\s+ui\.ui2d\b[^;\n]*;)", RegexOptions.Multiline).Replace(text, "$1\nusing ui.theme;", 1);
    }
}
