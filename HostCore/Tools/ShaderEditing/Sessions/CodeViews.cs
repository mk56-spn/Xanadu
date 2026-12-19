using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A session's views of the code (<see cref="CodeView"/>) in their row: one, or two side by side with a split between
/// that drags the first's width. SPLIT (or Ctrl+\) adds the second on the next of the stack's files, its CLOSE takes
/// it away (<see cref="ViewInputSystem"/>). The one <see cref="Selected"/> last had the keys.
/// </summary>
internal static class CodeViews
{
    /// <summary>Views side by side, at most.</summary>
    public const int Most = 2;

    /// <summary>The least either view is dragged to.</summary>
    private const float Least = 240;

    /// <summary>Starts with two views (<c>--split</c>), as if SPLIT were pressed once the row is laid out.</summary>
    public static bool StartSplit { get; set; }

    /// <summary>The row of the session's views.</summary>
    public static Entity Row(Entity session)
    {
        foreach (EntityLink<Owner> link in session.GetIncomingLinks<Owner>())
        {
            if (link.Entity.HasComponent<ViewRow>())
                return link.Entity;
        }

        return default;
    }

    /// <summary>The session's views, left to right.</summary>
    public static List<EditorGroup> Of(Entity session)
    {
        var views = new List<EditorGroup>();
        if (Row(session) is { IsNull: false } row)
        {
            foreach (Entity child in row.ChildEntities)
            {
                if (child.Tags.Has<CodeView>())
                    views.Add(child.GetComponent<ViewParts>().Value);
            }
        }

        return views;
    }

    /// <summary>The view that last had the keys.</summary>
    public static EditorGroup Selected(Entity session)
    {
        List<EditorGroup> views = Of(session);
        return views.Find(view => view.Column.Entity.Tags.Has<Selected>()) ?? views[0];
    }

    /// <summary>Makes <paramref name="view"/> the one that last had the keys.</summary>
    public static void Select(EditorGroup view)
    {
        foreach (EditorGroup other in Of(view.Session))
            other.Column.Entity.RemoveTag<Selected>();
        view.Column.Entity.AddTag<Selected>();
    }

    /// <summary>The first view, on <paramref name="text"/>, in the row it is told to make its views in.</summary>
    public static EditorGroup Start(ShaderCodeEditor code, UiNode row, ViewRow made, Entity text)
    {
        row.With(made).With(new Owner(code.Session));
        EditorGroup first = Make(code, row, text, closes: false);
        first.Column.Entity.AddTag<Selected>();
        return first;
    }

    private static EditorGroup Make(ShaderCodeEditor code, UiNode row, Entity text, bool closes)
    {
        ViewRow made = row.Entity.GetComponent<ViewRow>();
        return new EditorGroup(code, row, made.Parent, text, made.Hints, made.Colours, alone: made.Splits, closes, made.World);
    }

    /// <summary>A second view beside the first, on the next of the stack's files (the same one when there is one), with the keys.</summary>
    public static void Split(ShaderCodeEditor code)
    {
        Entity session = code.Session;
        List<EditorGroup> views = Of(session);
        if (views.Count >= Most)
            return;
        UiNode row = UiNode.Wrap(Row(session));
        // The first view takes a fixed half the split drags; the new one grows into the rest.
        float half = MathF.Round(UiLayout.Box(row.Entity).Size.X / 2);
        views[0].Column.Grow(0).Width(half);
        row.Split(min: Least, rest: Least, @default: half);
        List<Entity> files = Texts.StackFiles(session);
        Entity main = Selected(session).Main;
        int at = files.IndexOf(main);
        EditorGroup made = Make(code, row, files.Count > 1 ? files[(at + 1) % files.Count] : main, closes: true);
        Select(made);
        made.Focus();
    }

    /// <summary>A view goes, and the first takes the whole row again, with the keys.</summary>
    public static void Close(EditorGroup view)
    {
        Entity session = view.Session;
        List<EditorGroup> views = Of(session);
        if (views.Count <= 1)
            return;
        Entity row = Row(session);
        view.Dispose();
        foreach (Entity child in row.ChildEntities)
        {
            if (!child.Tags.Has<CodeView>())
            {
                UiLayout.DeleteSubtree(child);
                break;
            }
        }

        EditorGroup first = Of(session)[0];
        first.Column.Grow();
        Select(first);
        first.Focus();
    }

    /// <summary>Back to the first view alone, on <paramref name="text"/> (the docs' next step, a stack opened afresh).</summary>
    public static void Reset(Entity session, Entity text)
    {
        List<EditorGroup> views = Of(session);
        for (int i = views.Count - 1; i > 0; i--)
            Close(views[i]);
        views[0].Reset(text);
    }

    /// <summary>The view other than the selected one showing <paramref name="text"/> now; null when none does.</summary>
    public static EditorGroup? Showing(Entity session, Entity text)
    {
        EditorGroup selected = Selected(session);
        return Of(session).Find(view => view != selected && view.Shown == text);
    }

    /// <summary>Whether any view holds a tab on <paramref name="text"/>.</summary>
    public static bool Hold(Entity session, Entity text) => Of(session).Exists(view => view.Holds(text));

    /// <summary>Hides the code (the graph board stands in its place) or shows it again.</summary>
    public static void Hide(Entity session, bool hidden)
    {
        foreach (EditorGroup view in Of(session))
            view.Hide(hidden);
        UiLayout.SetHidden(Row(session), hidden);
    }

    /// <summary>Every view and their row go (the session's editor closes).</summary>
    public static void Delete(Entity session)
    {
        Entity row = Row(session);
        foreach (EditorGroup view in Of(session))
            view.Dispose();
        UiLayout.DeleteSubtree(row);
    }
}
