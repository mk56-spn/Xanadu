using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;
using Xanadu.Logic.Docs;
using Xanadu.Model.Docs;
using Xanadu.Screens.Shared;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Core.Theme.UiMetrics;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Screens.Docs;

/// <summary>
/// The docs as a panel the full height of the screen, dropping in from above: the chapters as a
/// strip of tabs along its top, a chapter with several pages a second strip
/// under it, and the open page below across the whole width: its title in bold
/// over its blocks (text, live shaders, a walkthrough: the shader editor with a
/// button per step and RESET), scrolling when it runs long. Every page is built
/// once; only the open one is shown.
/// </summary>
public sealed class DocsLayout : IScreenLayout<DocsLogic>
{
    /// <summary>The panel takes the whole stage, top to bottom.</summary>
    private static readonly float PanelHeight = UiStage.Full.Height;
    private const float DropSeconds = 0.22f;

    private static readonly Flex Fill = new(Grow: 1, Cross: Cross.Stretch);

    private readonly List<Button> _chapters = [];

    /// <summary>Per chapter, its strip of page tabs; null for a chapter with one page.</summary>
    private readonly List<PillStrip?> _strips = [];

    /// <summary>Per page (as <see cref="DocsLogic.Pages"/> lists them), its tab; null when its chapter has none.</summary>
    private readonly List<Button?> _tabs = [];

    private readonly List<Scroll> _pages = [];
    private readonly List<Walk> _walks = [];
    private Column _panel = null!;
    private int _shown = -1;

    /// <summary>
    /// A walkthrough editor's least height: with its step's words, about a page, the code needs the rows. It grows
    /// when its column under the preview needs more, so nothing after it is drawn over it.
    /// </summary>
    private const float EditorHeight = 780;

    /// <summary>The step buttons' width, the same for each number so the pill keeps its size as it glides.</summary>
    private const float StepWidth = 44;

    /// <summary>A walkthrough as built: its step buttons, the step's words, the editor's slot, and the step last opened in it.</summary>
    private sealed class Walk(List<Button> steps, Label text, Custom slot)
    {
        public readonly List<Button> Steps = steps;
        public readonly Label Text = text;
        public readonly Custom Slot = slot;
        public (int Step, int Opened) Shown = (-1, -1);
    }

    public string Name => "DROP";

    /// <summary>Plays the opening: the panel drops from above the screen as the backing fades in.</summary>
    public void DropIn(Entity layer)
    {
        Clip drop = Clip.FromNow(DropSeconds).Eased(EasePreset.CubicOut);
        UiTween.Clear(layer);
        UiTween.Clear(_panel.Node);
        UiTween.Play(layer, Tween.FadeOpacityIn(0f, drop));
        UiTween.MoveIn(_panel.Node, new Vector2(0, -PanelHeight), drop);
    }

    public void Build(UiNode layer, DocsLogic logic)
    {
        layer.Backing().Input().Add(
            (_panel = new Column(height: PanelHeight, stretch: true, cross: Cross.Stretch, tone: Tone.Solid)
            {
                new Column(Fill, pad: Space.Xl, gap: Space.Md, cross: Cross.Stretch)
                {
                    new Row(gap: Space.Lg, cross: Cross.Center)
                    {
                        new Label(DocsStrings.Title, UiType.Heading, ink: Ink.Accent),
                        new PillStrip(gap: Space.Xs) { logic.Chapters.Select(Chapter) },
                        new Spacer(),
                        new Button(DocsStrings.Close, tone: Tone.Quiet, cmd: Cmd(DocsEntrance.Close), tip: DocsStrings.CloseTip),
                    },
                    logic.Chapters.Select((chapter, c) => Strip(logic, chapter, c)),
                    new Column(Fill, pad: Space.Lg, cross: Cross.Stretch, tone: Tone.Backing)
                    {
                        logic.Pages.Select(page => Page(logic, page.Page)),
                    },
                },
            }));
    }

    public void Refresh(DocsLogic logic)
    {
        for (int w = 0; w < _walks.Count; w++)
            RefreshWalk(logic, w);
        if (_shown == logic.Reading)
            return;

        _shown = logic.Reading;
        _chapters[logic.Current].Node.Pick();
        _tabs[logic.Reading]?.Node.Pick();
        for (int i = 0; i < _chapters.Count; i++)
            _strips[i]?.Node.Hidden(i != logic.Current);
        for (int i = 0; i < _pages.Count; i++)
            _pages[i].Node.Hidden(i != logic.Reading);
    }

    private Button Chapter(DocChapter chapter, int index)
    {
        var button = new Button(chapter.Name, tone: Tone.Quiet, cmd: Cmd(DocsEntrance.Open, index));
        _chapters.Add(button);
        return button;
    }

    /// <summary>A chapter's page tabs, smaller than the chapters'; nothing for a chapter with one page.</summary>
    private PillStrip? Strip(DocsLogic logic, DocChapter chapter, int index)
    {
        bool tabbed = chapter.Pages.Count > 1;
        for (int i = 0; i < logic.Pages.Count; i++)
        {
            if (logic.Pages[i].Chapter == index)
                _tabs.Add(tabbed ? new Button(logic.Pages[i].Page.Name, UiType.Small, Tone.Quiet, Cmd(DocsEntrance.Read, i)) : null);
        }

        PillStrip? strip = tabbed ? new PillStrip(gap: Space.Xs) { _tabs.Skip(_tabs.Count - chapter.Pages.Count) } : null;
        _strips.Add(strip);
        return strip;
    }

    /// <summary>A walkthrough whose step was picked or put back: the step's words, its button chosen, its code opened afresh.</summary>
    private void RefreshWalk(DocsLogic logic, int w)
    {
        Walk walk = _walks[w];
        (int step, int opened) = (logic.StepOf(w), logic.Opened(w));
        if (walk.Shown == (step, opened))
            return;

        walk.Shown = (step, opened);
        int first = logic.Steps.FindIndex(s => s.Walkthrough == w);
        walk.Steps[step - first].Node.Pick();
        DocStep shown = logic.Steps[step].Step;
        walk.Text.Node.SetText($"{step - first + 1}. {shown.Text}");
        walk.Slot.Node.Entity.EmitSignal(new EditShaderStack(shown.Path));
    }

    /// <summary>A page: its title, then its blocks in order, in a scroll that takes the panel's room.</summary>
    private Scroll Page(DocsLogic logic, DocPage page)
    {
        var scroll = new Scroll(grow: 1, stretch: true)
        {
            new Column(gap: Space.Lg, cross: Cross.Start)
            {
                new Label(page.Title, UiType.Title, bold: true),
                page.Blocks.Select(block => Block(logic, block)),
            },
        };
        _pages.Add(scroll);
        return scroll;
    }

    private UiSpec Block(DocsLogic logic, DocBlock block) => block switch
    {
        DocText text => new Label(text.Text, wrap: true, stretch: true),
        DocShader shader => ShaderBox(shader),
        DocWalkthrough => Walkthrough(logic),
        _ => throw new ArgumentOutOfRangeException(nameof(block), block, "A block the docs can't lay out."),
    };

    /// <summary>
    /// The next walkthrough: a button per step and RESET over the step's words, then a node the host fills with
    /// the shader editor (tagged <see cref="ShaderEditorSlot"/>), opened on a step by <see cref="RefreshWalk"/>.
    /// </summary>
    private Column Walkthrough(DocsLogic logic)
    {
        int w = _walks.Count;
        List<Button> steps = [];
        for (int i = 0; i < logic.Steps.Count; i++)
        {
            if (logic.Steps[i].Walkthrough == w)
                steps.Add(new Button($"{steps.Count + 1}", tone: Tone.Quiet, cmd: Cmd(DocsEntrance.Step, i), tip: DocsStrings.StepTip, width: StepWidth));
        }

        var walk = new Walk(steps, new Label(wrap: true, stretch: true),
            new Custom(parent => EditorSlot(parent), stretch: true));
        _walks.Add(walk);
        return new Column(gap: Space.Md, cross: Cross.Stretch, stretch: true)
        {
            new Row(gap: Space.Xs, cross: Cross.Center)
            {
                new Label(DocsStrings.Steps, UiType.Small, ink: Ink.Dim),
                new PillStrip(gap: Space.Xs) { steps },
                new Spacer(),
                new Button(DocsStrings.Reset, tone: Tone.Quiet, cmd: Cmd(DocsEntrance.Reset, w), tip: DocsStrings.ResetTip),
            },
            walk.Text,
            walk.Slot,
        };
    }

    /// <summary>The node the host fills with the shader editor once it is told what to edit.</summary>
    private static UiNode EditorSlot(UiNode parent)
    {
        UiNode slot = parent.Column().MinHeight(EditorHeight).Cross(StackCrossAlignment.Stretch);
        slot.Entity.AddTag<ShaderEditorSlot>();
        return slot;
    }

    /// <summary>A box the shader draws itself into; without assets (tests) it stays a plain box.</summary>
    private static Custom ShaderBox(DocShader shader) => new(parent =>
    {
        UiNode box = parent.Rect(Colors.White, size: new Vector2(shader.Width, shader.Height));
        if (parent.LoadsAssets)
            box.With(new UiMaterial(new CanvasMaterial(shader.Path)));
        return box;
    });
}
