using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Before and after on one preview: the stack as last saved runs as a second <see cref="EffectPreview"/> over the
/// edited one, on its clock, pointer, camera and values, clipped to its side of a divider the pointer drags (a
/// <see cref="UiSplit"/> on a frame over the square). The saved version compiles off the frame, as
/// <see cref="DragPreview"/>'s variant does, and only when the saved files (or the fixture) change. When the edits are
/// the saved files, one note says so and the edited preview shows whole.
/// </summary>
internal sealed class PreviewCompare : IDisposable
{
    private readonly string _label;
    private readonly Handle _clip;
    private readonly EffectPreview _saved;
    private readonly UiNode _layer, _frame, _left, _bar, _leftTag, _rightTag, _same;
    private (List<StackFile> Files, string? Fixture, Task<PreviewBuild?> Build)? _compile;
    private bool _built;
    private Rect2 _box, _framed;

    /// <summary>Where the divider is, as a fraction of the square's width from its left.</summary>
    private float _split = 0.5f;

    /// <summary>The edits against the saved files, worked out again only when either moves.</summary>
    private (int Version, List<StackFile> Saved, bool Same) _compared = (-1, [], false);

    /// <param name="under">The preview's item: the saved version draws over the edited one's, under its handles.</param>
    public PreviewCompare(EntityStore entities, CanvasRenderer renderer, Handle under, string label)
    {
        _label = label;
        _clip = CanvasChildren.Child(under);
        // Over the edited preview's paused still too, which is made later under the same item.
        CanvasServer.Current.SetZIndex(_clip, 1);
        CanvasServer.Current.SetClip(_clip, true);
        CanvasServer.Current.SetVisible(_clip, false);
        _saved = new EffectPreview(renderer, _clip, label, drawsPost: false);

        _layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewControls, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = _layer.Row().IgnoreLayout().Cross(StackCrossAlignment.Stretch);
        _left = _frame.Column().Width(0);
        _bar = _frame.Split(0, 0, 0).Tooltip("Drag to move the line between the saved and the edited stack; a double press puts it in the middle");
        UiNode right = _frame.Column().Grow();
        _leftTag = Tag(_left, UiEdge.Top);
        _rightTag = Tag(right, UiEdge.Top);
        _same = Tag(_frame, UiEdge.Top);
        Say(_same, "no changes from saved: the preview is the saved stack");
    }

    /// <summary>A label on an edge of <paramref name="parent"/> (clear of the square's corner buttons): a dark plate with one line on it.</summary>
    private static UiNode Tag(UiNode parent, UiEdge edge)
    {
        UiNode plate = parent.Row().Fill(UiRole.Backing).Pad(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Anchor(edge, UiMetrics.Space.Sm);
        plate.Text("", UiType.Caption, UiRole.TextBright);
        return plate;
    }

    /// <summary>What each label says, so a label's text is set only when it changes.</summary>
    private readonly Dictionary<Entity, string> _said = [];

    private void Say(UiNode tag, string words)
    {
        if (_said.TryGetValue(tag.Entity, out string? said) && said == words)
            return;
        _said[tag.Entity] = words;
        UiNode.Wrap(tag.Entity.ChildEntities[0]).SetText(words).Width(UiTextMetrics.Width(words, UiType.Caption));
    }

    /// <summary>
    /// Compiles the saved files off the frame unless they (and the fixture) are what the last compile read, and says
    /// whether the edits, at <paramref name="version"/>, are those files.
    /// </summary>
    public void Want(List<StackFile> saved, string? fixture, int version, Func<List<StackFile>> edited)
    {
        if (version != _compared.Version || !ReferenceEquals(saved, _compared.Saved))
            _compared = (version, saved, edited().OrderBy(file => file.Name, StringComparer.Ordinal)
                .SequenceEqual(saved.OrderBy(file => file.Name, StringComparer.Ordinal)));
        if (_compile is { } running && ReferenceEquals(running.Files, saved) && running.Fixture == fixture)
            return;
        _saved.UseFixture(fixture);
        string label = _label;
        EffectPreview preview = _saved;
        _compile = (saved, fixture, Task.Run(() =>
        {
            try
            {
                return (PreviewBuild?)preview.Compile(ShaderStack.Compose(label, saved));
            }
            catch (Exception)
            {
                return null; // The saved stack doesn't compile: its side says so.
            }
        }));
        _built = false;
    }

    /// <summary>
    /// Each frame, after the edited preview ran: the saved one follows the square, the divider and the edited one's
    /// clock, pointer, camera and values. <paramref name="shown"/> false (a stack that draws nothing) hides it all.
    /// </summary>
    public void Follow(Rect2 box, bool swapped, bool shown, EffectPreview edited, Vector2 pointer, EditorTuning tuning, Vector4 camera)
    {
        if (_compile is { Build: { IsCompleted: true, Result: { } build } } && !_built)
        {
            _saved.Show(build);
            _built = true;
        }

        bool same = _compared.Same;
        _layer.Hidden(!shown);
        _same.Hidden(!same);
        foreach (UiNode part in (ReadOnlySpan<UiNode>)[_bar, _leftTag, _rightTag])
            part.Hidden(same);
        CanvasServer.Current.SetVisible(_clip, shown && !same && _built);
        if (!shown || box.Size.X <= 0)
            return;

        if (box != _framed)
        {
            _framed = box;
            _frame.Box(box);
        }
        if (same)
            return;

        if (box != _box)
        {
            _box = box;
            _left.Width(MathF.Round(_split * box.Size.X));
            _bar.Entity.GetComponent<UiSplit>().Default = MathF.Round(box.Size.X / 2);
            _saved.Place(box);
        }
        else
            _split = Math.Clamp(UiLayout.Box(_left.Entity).Size.X / box.Size.X, 0, 1);

        float cut = box.Position.X + _split * box.Size.X;
        Rect2 side = swapped ? new Rect2(cut, box.Position.Y, box.End.X - cut, box.Size.Y) : new Rect2(box.Position, cut - box.Position.X, box.Size.Y);
        CanvasServer.Current.SetCustomRect(_clip, true, side);

        string saved = _compile is { Build: { IsCompleted: true, Result: null } } ? "SAVED · doesn't compile" : _built ? "SAVED" : "SAVED · compiling…";
        Say(_leftTag, swapped ? "EDITED" : saved);
        Say(_rightTag, swapped ? saved : "EDITED");

        if (_saved.Material is { } material)
            material.Clock = edited.Run.Clock;
        _saved.UseCamera(camera);
        _saved.Update(pointer, tuning, movedOnly: true);
    }

    public void Dispose()
    {
        _saved.Dispose();
        CanvasServer.Current.Free(_clip);
        UiLayout.DeleteSubtree(_layer.Entity);
    }
}
