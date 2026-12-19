using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Before and after on one preview: the stack as last saved runs as a second preview over the edited one, on its clock,
/// pointer, camera and values, clipped to its side of a divider the pointer drags (a <see cref="UiSplit"/> on a frame
/// over the square). A canvas stack's saved side is a second <see cref="EffectPreview"/>; a Spine stack's is its own
/// world (<see cref="CompareSpineWorld"/>) fed the edited run's frames from the same tape. The saved version compiles
/// off the frame, as <see cref="DragPreview"/>'s variant does, and only when the saved files (or the fixture) change;
/// errors in it are reported as problems (<see cref="Problem"/>). When the edits are the saved files, one note says so
/// and the edited preview shows whole.
/// </summary>
internal sealed class PreviewCompare : IDisposable
{
    private readonly string _label;
    private readonly Handle _clip;
    private readonly EffectPreview _saved;
    private readonly CompareSpineWorld _spineWorld;
    private readonly UiNode _layer, _frame, _left, _bar, _leftTag, _rightTag, _same;
    private (List<StackFile> Files, string? Fixture, Task<Outcome> Build)? _compile;
    private bool _built, _spineBuilt;
    private WorldRun? _attachedRun;
    private Rect2 _box, _framed;

    /// <summary>What the saved stack's compile handed back, or why it failed.</summary>
    private sealed record Outcome(PreviewBuild? Build, string? Error);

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
        _spineWorld = new CompareSpineWorld(_saved.Spine);

        _layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewControls, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = _layer.Row().IgnoreLayout().Cross(StackCrossAlignment.Stretch);
        _left = _frame.Column().Width(0);
        _bar = _frame.Split(0, 0, 0).Tooltip("Drag to move the line between the saved and the edited stack; a double press puts it in the middle");
        UiNode right = _frame.Column().Grow();
        _leftTag = Tag(_left, UiEdge.Top);
        _rightTag = Tag(right, UiEdge.Top);
        _same = Tag(_frame, UiEdge.Top);
        SetTag(_same, "no changes from saved: the preview is the saved stack");
    }

    /// <summary>A label on an edge of <paramref name="parent"/> (clear of the square's corner buttons): a dark plate with one line on it.</summary>
    private static UiNode Tag(UiNode parent, UiEdge edge)
    {
        UiNode plate = parent.Row().Fill(UiRole.Backing).Pad(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Anchor(edge, UiMetrics.Space.Sm);
        plate.Text("", UiType.Caption, UiRole.TextBright);
        return plate;
    }

    /// <summary>What each label says, so a label's text is set only when it changes.</summary>
    private readonly Dictionary<Entity, string> _tagText = [];

    private void SetTag(UiNode tag, string words)
    {
        if (_tagText.TryGetValue(tag.Entity, out string? shown) && shown == words)
            return;
        _tagText[tag.Entity] = words;
        UiNode.Wrap(tag.Entity.ChildEntities[0]).SetText(words).Width(UiTextMetrics.Width(words, UiType.Caption));
    }

    /// <summary>
    /// Compiles the saved files off the frame unless they (and the fixture) are what the last compile read, and says
    /// whether the edits, at <paramref name="version"/>, are those files.
    /// </summary>
    public void Update(List<StackFile> saved, string? fixture, int version, Func<List<StackFile>> edited)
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
                return new Outcome(preview.Compile(ShaderStack.Compose(label, saved)), null);
            }
            catch (Exception error)
            {
                return new Outcome(null, error.Message);
            }
        }));
        _built = false;
        _spineBuilt = false;
    }

    /// <summary>What stops the saved stack, as a problem on the session; null while it runs (or compiles) fine.</summary>
    public string? Problem
    {
        get
        {
            if (_compile is { Build.IsCompleted: true } done && done.Build.Result is { } outcome)
            {
                if (outcome.Error is { } error)
                    return ErrorWords(error);
                if (outcome.Build is null)
                    return null;
            }
            if (_spineBuilt && _spineWorld.Problem is { } problem)
                return ErrorWords(problem);
            return null;
        }
    }

    private static string ErrorWords(string error)
    {
        List<string> messages = [.. SlangProblems.Parse(error, "").Select(problem => problem.Message).Where(message => message.Length > 0).Distinct()];
        string text = messages.Count > 0 ? string.Join("; ", messages) : error;
        return "saved stack: " + text.ReplaceLineEndings(" ").Trim();
    }

    /// <summary>
    /// Each frame, after the edited preview ran: the saved one follows the square, the divider and the edited one's
    /// clock, pointer, camera and values. <paramref name="shown"/> false (a stack that draws nothing) hides it all.
    /// </summary>
    public void Follow(Rect2 box, bool swapped, bool shown, EffectPreview edited, Vector2 pointer, EditorTuning tuning, Vector4 camera)
    {
        bool same = _compared.Same;
        bool active = shown && !same && box.Size.X > 0;
        if (_compile is { Build.IsCompleted: true } done && !_built)
            ShowSaved(done.Build.Result, active);
        bool spineShown = _spineBuilt && _built && active && edited.Spine.Active
            && (edited.Game is null || (edited.Game.Stack == edited.Label && edited.Game.Waiting is null));
        Attach(spineShown ? edited.Spine.Run : null);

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

        string saved = SavedWords();
        SetTag(_leftTag, swapped ? "EDITED" : saved);
        SetTag(_rightTag, swapped ? saved : "EDITED");

        if (_spineBuilt)
        {
            _spineWorld.Fixed = edited.Spine.Fixed;
            _spineWorld.UpdateHost();
        }
        else
        {
            if (_saved.Material is { } material)
                material.Clock = edited.Run.Clock;
            _saved.UseCamera(camera);
            _saved.Update(pointer, tuning, movedOnly: true);
        }
    }

    private void ShowSaved(Outcome outcome, bool active)
    {
        if (outcome.Build is not { } build)
            return;
        if (build.Result is SpinePlan plan)
        {
            if (!active)
                return; // Still the same as saved: no second world until the edits differ.
            _spineWorld.Show(plan);
            _built = true;
            _spineBuilt = true;
            return;
        }
        _saved.Show(build);
        _built = true;
        _spineBuilt = false;
    }

    private string SavedWords()
    {
        if (_compile is not { Build.IsCompleted: true } done)
            return "SAVED · compiling…";
        Outcome outcome = done.Build.Result;
        if (outcome.Error is not null || outcome.Build is null)
            return "SAVED · doesn't compile";
        if (_spineBuilt && _spineWorld.Problem is not null)
            return "SAVED · stopped";
        return _built ? "SAVED" : "SAVED · compiling…";
    }

    private void Attach(WorldRun? run)
    {
        if (ReferenceEquals(_attachedRun, run))
            return;
        if (_attachedRun is { } old && ReferenceEquals(old.Mirror, _spineWorld))
            old.Mirror = null;
        _attachedRun = run;
        if (run is not null)
        {
            run.Mirror = _spineWorld;
            if (run.Paused)
                run.Again(); // Have the held frame run once more so the newly attached saved world catches up on it.
        }
    }

    public void Dispose()
    {
        Attach(null);
        _saved.Dispose();
        CanvasServer.Current.Free(_clip);
        UiLayout.DeleteSubtree(_layer.Entity);
    }
}
