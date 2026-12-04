using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A session's views of the code (<see cref="EditorGroup"/>) in one row: one, or two side by side with a split
/// between that drags the first's width. SPLIT (or Ctrl+\) adds the second on the next of the stack's files, its
/// CLOSE takes it away. <see cref="Focused"/> is the view that last had the keys: the one the files, the problems and
/// the clips open texts in.
/// </summary>
internal sealed class EditorGroups(ShaderCodeEditor session, EntityStore entities, UiNode row, Handle parent, SlangHints hints,
    SlangColours colours, bool splits) : IDisposable
{
    /// <summary>Views side by side, at most.</summary>
    private const int Most = 2;

    /// <summary>The least either view is dragged to.</summary>
    private const float Least = 240;

    private readonly List<EditorGroup> _groups = [];
    private UiNode _split;

    public IReadOnlyList<EditorGroup> All => _groups;

    /// <summary>Starts with two views (<c>--split</c>), as if SPLIT were pressed once the row is laid out.</summary>
    public static bool StartSplit { get; set; }

    public EditorGroup Focused { get; set; } = null!;

    /// <summary>Whether any view has the keys.</summary>
    public bool AnyFocused => _groups.Exists(group => group.Focused);

    /// <summary>Whether a text of the shader was edited this frame, in any view.</summary>
    public bool Edited => _groups.Exists(group => group.Did.Edited && group.OnMain);

    /// <summary>The first view, on <paramref name="tab"/>; made once, before anything else draws.</summary>
    public void Start(Entity tab) => Focused = Add(tab);

    private EditorGroup Add(Entity tab)
    {
        if (_groups.Count > 0)
        {
            // The first view takes a fixed half the split drags; the new one grows into the rest.
            float half = MathF.Round(UiLayout.Box(row.Entity).Size.X / 2);
            _groups[0].Column.Grow(0).Width(half);
            _split = row.Split(min: Least, rest: Least, @default: half);
        }

        var group = new EditorGroup(session, entities, row, parent, tab, hints, colours, alone: splits, closes: _groups.Count > 0);
        _groups.Add(group);
        return group;
    }

    /// <summary>A second view beside the first, on the next of <paramref name="files"/> (the same one when there is one).</summary>
    private void Split(IReadOnlyList<Entity> files)
    {
        if (_groups.Count >= Most)
            return;
        int at = files.ToList().IndexOf(Focused.Main);
        Focused = Add(files.Count > 1 ? files[(at + 1) % files.Count] : Focused.Main);
        Focused.Focus();
    }

    /// <summary>A view goes, and the first takes the whole row again.</summary>
    private void Close(EditorGroup group)
    {
        if (_groups.Count <= 1)
            return;
        _groups.Remove(group);
        group.Dispose();
        UiLayout.DeleteSubtree(_split.Entity);
        _groups[0].Column.Grow();
        Focused = _groups[0];
        Focused.Focus();
    }

    /// <summary>Back to the first view alone, on <paramref name="tab"/> (the docs' next step).</summary>
    public void Reset(Entity tab)
    {
        while (_groups.Count > 1)
            Close(_groups[^1]);
        Focused = _groups[0];
        Focused.Reset(tab);
    }

    /// <summary>The other view showing <paramref name="tab"/> now, if one does.</summary>
    public EditorGroup? Showing(Entity tab) => _groups.Find(group => group != Focused && group.Shown == tab);

    /// <summary>Every frame first: the boxes follow the layout and the view with the keys is the focused one.</summary>
    public void Follow()
    {
        foreach (EditorGroup group in _groups)
            group.Follow();
        if (_groups.Find(group => group.Focused) is { } focused)
            Focused = focused;
    }

    /// <summary>Each view's question and tab presses, SPLIT, CLOSE and Ctrl+\; true while a question is open.</summary>
    public bool Answer(MoonWorks.Input.Inputs? inputs, IReadOnlyList<Entity> files)
    {
        bool asking = false;
        foreach (EditorGroup group in _groups.ToList())
        {
            asking |= group.Answer(inputs, out bool split, out bool close);
            if (split)
                Split(files);
            else if (close)
                Close(group);
        }

        if (StartSplit && splits && UiLayout.Box(row.Entity).Size.X > 0)
        {
            StartSplit = false;
            Split(files);
        }

        if (splits && inputs?.Keyboard is { } keys && keys.IsDown(MoonWorks.Input.KeyCode.LeftControl)
            && keys.IsPressed(MoonWorks.Input.KeyCode.Backslash))
            Split(files);
        return asking;
    }

    public void FollowPopups(EditorLibrary library, float delta)
    {
        foreach (EditorGroup group in _groups)
            group.FollowPopups(library, delta);
    }

    public void Draw()
    {
        foreach (EditorGroup group in _groups)
        {
            group.Splits = _groups.Count < Most;
            group.Draw();
        }
    }

    /// <summary>Hides the code (the graph board stands in its place) or shows it again.</summary>
    public void Hide(bool hidden)
    {
        foreach (EditorGroup group in _groups)
            group.Hide(hidden);
        row.Hidden(hidden);
    }

    public void Dispose()
    {
        foreach (EditorGroup group in _groups)
            group.Dispose();
        UiLayout.DeleteSubtree(row.Entity);
    }
}
