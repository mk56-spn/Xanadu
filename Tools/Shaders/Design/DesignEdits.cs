using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Host.Tools.ShaderEditing;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// What an act comes to: the changes of the row's scene and the edits of the running game that say the same (none: nothing
/// is done), the entity selected after it, and what to say.
/// </summary>
internal sealed record DesignEdit(DesignRow Of, string Said, uint Selects, IReadOnlyList<SceneChange> Changes, IReadOnlyList<DesignRowEdit> Rows);

/// <summary>
/// What the UI section's acts do to a scene. A widget in a container that lines up its widgets has a place among them; at a
/// scene's top, or in a container that doesn't, it has a <c>Position</c>.
/// </summary>
/// <param name="widgetOf">What the running game says of a row; null while it doesn't show it.</param>
/// <param name="target">The size of the game's target.</param>
internal sealed class DesignEdits(IReadOnlyList<DesignRow> rows, SceneDocument document, Func<DesignRow, SceneWidget?> widgetOf, (uint Width, uint Height) target)
{
    public DesignEdit? Of(DesignAct act, DesignRow? row) => act.Act switch
    {
        DesignAct.Add => AddBeside(row ?? rows[0], act.A),
        DesignAct.AddAt => Add(row ?? rows[0], BeforeOf(act), act.A, act.At),
        _ when row is null => null,
        _ when row.Node is null => Not(row, "That is the scene itself: select a widget in it"),
        DesignAct.Drop or DesignAct.Nudge or DesignAct.MoveUp or DesignAct.MoveDown or DesignAct.Copy or DesignAct.Delete when row.PartOf is { } whole =>
            Not(row, $"{row.Label} is part of {whole}: change it there, or take its values back in the code"),
        DesignAct.Drop or DesignAct.Nudge => Drop(row, act.A < rows.Count ? rows[(int)act.A] : SceneOf(row), BeforeOf(act), act.At),
        DesignAct.Resize => Resize(row, act.A, act.At),
        DesignAct.MoveUp or DesignAct.MoveDown => Shift(row, act.Act == DesignAct.MoveDown),
        DesignAct.Copy => Copy(row),
        DesignAct.Delete => new DesignEdit(row, $"{row.Label} deleted", rows[row.Parent].Key, [new RemoveWidget(row.Key)], [new(SpineEdit.Delete(0), row.Key)]),
        _ => null,
    };

    private static DesignEdit Not(DesignRow row, string why) => new(row, why, row.Key, [], []);

    private uint BeforeOf(DesignAct act) => act.Before < rows.Count ? rows[(int)act.Before].Key : SceneChange.None;
    private DesignRow SceneOf(DesignRow row) => row.Node is null ? row : SceneOf(rows[row.Parent]);
    private int DepthOf(DesignRow row) => row.Node is null ? 0 : 1 + DepthOf(rows[row.Parent]);

    /// <summary>Whether a container lines its widgets up; one the game doesn't show yet is taken to, as every one added here does.</summary>
    private bool Stacks(DesignRow container) => container.Node is not null && (widgetOf(container)?.Stacked ?? true);

    /// <summary>A click adds inside the selected container, or right after a selected widget that can't hold any.</summary>
    private DesignEdit AddBeside(DesignRow selected, uint what)
    {
        DesignRow into = selected.Container ? selected : rows[selected.Parent];
        // At the top each new one is a step down from the last, so none hides another.
        float step = 48f * (rows.Count(r => r.Parent >= 0 && ReferenceEquals(rows[r.Parent], into)) % 8);
        return Add(into, selected.Container ? SceneChange.None : NextOf(selected), what, into.Node is null ? new Vector2(160f + step, 120f + step) : new Vector2(16f + step, 16f + step));
    }

    private DesignEdit Add(DesignRow into, uint before, uint what, Vector2 at)
    {
        if (!document.Names(into.File).HasUi)
            return Not(into, "This file doesn't use ui.ui2d, whose widgets are added here");
        List<SceneChange> changes = [];
        List<DesignRowEdit> edits = [];
        List<uint> keys = [];
        foreach ((uint entry, int inside) in ScenePalette.Parts(what, DepthOf(into)))
        {
            uint key = document.NewKey(), parent = inside < 0 ? into.Key : keys[inside], next = inside < 0 ? before : SceneChange.None;
            keys.Add(key);
            changes.Add(new PlaceWidget(key, entry, parent, next));
            edits.Add(new(SpineEdit.Place(entry, 0, 0, SceneBlocks.NumberPrefix + into.Scene, 0, 0, 0), Target: parent, Before: next, Makes: key));
            if (inside < 0 && !Stacks(into))
                Place(into, key, at, changes, edits, made: true);
        }
        return new DesignEdit(into, $"{ScenePalette.NameOf(ScenePalette.EntryOf(what, 0))} added to {into.Label}", keys[0], changes, edits);
    }

    /// <summary>Puts a widget at <paramref name="at"/>, from its parent's left top or from the <paramref name="anchor"/> it has.</summary>
    private void Place(DesignRow row, uint key, Vector2 at, List<SceneChange> changes, List<DesignRowEdit> edits, bool made = false, Vector2 anchor = default)
    {
        changes.Add(new PutMember(key, document.Names(row.File).Written($"ui.Position({Float2(at)}{(anchor == default ? "" : ", " + Float2(anchor))})")));
        edits.Add(new(SpineEdit.Set(0, "Position", "offset", new Vector4(at.X, at.Y, 0f, 0f)), made ? SceneChange.None : key));
    }

    /// <summary>
    /// Puts a widget at <paramref name="at"/> in the container it is in, from the anchor it has; returns the offset written.
    /// </summary>
    /// <param name="size">The size it is about to have; null when it keeps its own.</param>
    private Vector2 PlaceAgain(DesignRow row, DesignRow into, Vector2 at, Vector2? size, List<SceneChange> changes, List<DesignRowEdit> edits)
    {
        Vector2 anchor = widgetOf(row)?.Anchor ?? default;
        if (anchor != default && widgetOf(row) is { } widget)
        {
            Vector2 around = into.Node is not null && widgetOf(into) is { } parent ? new Vector2(parent.Rect.Z, parent.Rect.W) : new Vector2(target.Width, target.Height);
            at -= Vector2.Round(anchor * (around - (size ?? new Vector2(widget.Rect.Z, widget.Rect.W))));
        }
        Place(row, row.Key, at, changes, edits, anchor: anchor);
        return at;
    }

    private DesignEdit Drop(DesignRow row, DesignRow into, uint before, Vector2 at)
    {
        List<SceneChange> changes = [];
        List<DesignRowEdit> edits = [];
        bool stays = ReferenceEquals(rows[row.Parent], into);
        if (stays && (into.Node is null || !Stacks(into) || widgetOf(row) is { Free: true }))
        {
            at = PlaceAgain(row, into, at, null, changes, edits);
            return new DesignEdit(row, $"{row.Label} moved to {SceneEdit.Written(at.X)}, {SceneEdit.Written(at.Y)}", row.Key, changes, edits);
        }
        if (into.File != row.File || into.Scene != row.Scene)
            return Not(row, $"{into.Label} is in another scene");
        if (before == row.Key || stays && before == NextOf(row))
            return Not(row, $"{row.Label} is there already");
        changes.Add(new MoveWidget(row.Key, into.Key, before));
        edits.Add(new(SpineEdit.MoveBefore(0, 0, 0, 0), row.Key, into.Key, before));
        if (Stacks(into))
        {
            changes.Add(new DropMember(row.Key, "Position"));
            edits.Add(new(SpineEdit.Component(0, "Position", false), row.Key));
        }
        else
        {
            Place(row, row.Key, at, changes, edits);
            edits.Add(new(SpineEdit.Set(0, "Position", "anchor", default), row.Key));
        }
        return new DesignEdit(row, $"{row.Label} moved into {into.Label}", row.Key, changes, edits);
    }

    /// <summary>
    /// Sets the least size of the sides moved; the other keeps its own, which a container may have stretched. A widget placed
    /// by a <c>Position</c> keeps the sides that weren't moved where they are.
    /// </summary>
    private DesignEdit Resize(DesignRow row, uint sides, Vector2 size)
    {
        if (widgetOf(row) is not { } widget)
            return Not(row, $"{row.Label} isn't on screen yet");
        bool left = (sides & 4) != 0, top = (sides & 8) != 0, wide = left || (sides & 1) != 0, tall = top || (sides & 2) != 0;
        size = new Vector2(wide ? size.X : widget.MinSize.X, tall ? size.Y : widget.MinSize.Y);
        // Only the size's numbers change where the source has them, so its padding stays as it is written.
        string padding = widget.Padding.X == widget.Padding.Y ? SceneEdit.Written(widget.Padding.X) : Float2(widget.Padding);
        List<SceneChange> changes = [new SetField(row.Key, "Box", ["minSize", "padding"], 0, [size.X, size.Y], document.Names(row.File).Written($"ui.Box(minSize: {Float2(size)}, padding: {padding})"))];
        List<DesignRowEdit> edits = [new(SpineEdit.Set(0, "Box", "minSize", new Vector4(size.X, size.Y, 0f, 0f)), row.Key)];
        if (left || top || widget.Free && widget.Anchor != default)
        {
            if (row.PartOf is { } whole)
                return Not(row, $"{row.Label} is part of {whole}, which places it: drag its right or bottom edge");
            DesignRow into = rows[row.Parent];
            var old = new Vector2(widget.Rect.Z, widget.Rect.W);
            var now = new Vector2(wide ? size.X : old.X, tall ? size.Y : old.Y);
            Vector2 at = new Vector2(widget.Rect.X, widget.Rect.Y) + new Vector2(left ? old.X - now.X : 0f, top ? old.Y - now.Y : 0f);
            if (into.Node is not null && widgetOf(into) is { } around)
                at -= new Vector2(around.Rect.X, around.Rect.Y);
            PlaceAgain(row, into, at, now, changes, edits);
        }
        return new DesignEdit(row, $"{row.Label} is at least {SceneEdit.Written(size.X)} x {SceneEdit.Written(size.Y)}", row.Key, changes, edits);
    }

    private DesignEdit Shift(DesignRow row, bool down)
    {
        List<DesignRow> siblings = [.. rows.Where(r => r.Parent == row.Parent)];
        int at = siblings.IndexOf(row), to = down ? at + 2 : at - 1;
        if (to < 0 || to > siblings.Count)
            return Not(row, $"{row.Label} is {(down ? "last" : "first")} already");
        uint before = to < siblings.Count ? siblings[to].Key : SceneChange.None, into = rows[row.Parent].Key;
        // A scene's own widgets aren't in anything in the game: their order is only the source's.
        return new DesignEdit(row, $"{row.Label} moved {(down ? "down" : "up")}", row.Key, [new MoveWidget(row.Key, into, before)],
            into == SceneChange.None ? [] : [new(SpineEdit.MoveBefore(0, 0, 0, 0), row.Key, into, before)]);
    }

    private DesignEdit Copy(DesignRow row)
    {
        uint page = document.NewPage(row.Node!), key = row.Key ^ page;
        List<SceneChange> changes = [new CopyWidget(row.Key, page)];
        List<DesignRowEdit> edits = [new(SpineEdit.Copy(0, page, 0), row.Key, Makes: key)];
        // A copy placed by a Position would lie exactly over the one it was made from.
        if (widgetOf(row) is { Free: true } widget)
        {
            Vector2 origin = rows[row.Parent] is { Node: not null } parent && widgetOf(parent) is { } around ? new Vector2(around.Rect.X, around.Rect.Y) : default;
            Place(row, key, new Vector2(widget.Rect.X + 32f, widget.Rect.Y + 32f) - origin, changes, edits, made: true);
        }
        return new DesignEdit(row, $"{row.Label} copied", key, changes, edits);
    }

    /// <summary>The widget after <paramref name="row"/> in its container; none for the last.</summary>
    private uint NextOf(DesignRow row) => rows.SkipWhile(r => !ReferenceEquals(r, row)).Skip(1).FirstOrDefault(r => r.Parent == row.Parent)?.Key ?? SceneChange.None;

    private static string Float2(Vector2 v) => string.Create(CultureInfo.InvariantCulture, $"float2({SceneEdit.Written(v.X)}, {SceneEdit.Written(v.Y)})");
}
