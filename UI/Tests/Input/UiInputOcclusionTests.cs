using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Tests.Support.Fakes;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Debug;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Xanadu.Ui.Terminal;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests.Input;

[TestFixture]
public sealed class UiInputOcclusionTests : EcsSystemTest
{
    private static readonly Vector2 Center = new(200, 150);

    private ScriptedPointer _pointer = null!;
    private FakeKeyboard _keyboard = null!;

    protected override void OnEcsSetUp()
    {
        _pointer = new ScriptedPointer { Position = Center };
        _keyboard = new FakeKeyboard();
    }

    [Test]
    public void HigherLayerPanelOccludesLowerEntityButNotItsOwnChildren()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        UiNode under = baseLayer.Column();

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugPressed, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode panel = debugLayer.Column().Input();
        UiNode childScroll = panel.Column();

        GpuHit.Over(Store, Center, panel.Entity);

        Assert.That(UiInputHit.IsOccluded(Store, under.Entity), Is.True);
        Assert.That(UiInputHit.IsOccluded(Store, panel.Entity), Is.False);
        Assert.That(UiInputHit.IsOccluded(Store, childScroll.Entity), Is.False);
    }

    [Test]
    public void LowerLayerPanelDoesNotOccludeHigherLayerGrip()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        UiNode previewSlot = baseLayer.Column().Input();

        UiNode handleLayer = UiNode.Layer(Store, default, UiLayers.ShaderPreviewHandles, new FakeVisualRidFactory());
        UiNode grip = handleLayer.Grip(20).At(Center);

        GpuHit.Over(Store, Center, previewSlot.Entity);

        Assert.That(UiInputHit.IsOccluded(Store, grip.Entity), Is.False);
    }

    [Test]
    public void F3DebugOverlayPanelsTakeInput()
    {
        var toggle = new ManualToggle { Open = true };
        Root.Add(new DebugPressedOverlaySystem(toggle, Store, Root, visuals: new FakeVisualRidFactory()));
        Frame();

        int blockingPanels = 0;
        foreach (Entity entity in Store.Query().AllTags(Tags.Get<DebugUi, TakesInput>()).Entities)
            blockingPanels++;

        Assert.That(blockingPanels, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void TerminalDropDownPanelTakesInput()
    {
        var terminal = new TerminalSystem(Store, new TerminalCommands(), _keyboard);
        Root.Add(terminal);
        terminal.Show(true);
        Frame();

        int blocking = 0;
        foreach (Entity entity in Store.Query().AllTags(Tags.Get<DebugUi, TakesInput>()).Entities)
            blocking++;

        Assert.That(blocking, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void ALineRunsWithTheTerminalAway()
    {
        var commands = new TerminalCommands();
        commands.Add(new TerminalCommand("say", "Says so", [], _ => "so"));
        var terminal = new TerminalSystem(Store, commands, _keyboard);
        Root.Add(terminal);

        Assert.That(terminal.Run("say").Text, Is.EqualTo("so"));
        Assert.That(terminal.Run("nonsense").Failed, Is.True);
        Frame();
        Assert.That(terminal.IsOpen, Is.False);

        terminal.Run("terminal on");
        Assert.That(terminal.IsOpen, Is.True);
    }

    [Test]
    public void ScrollSystemStopsWheelWhenOccludedByDebugPanelAndStillScrollsInsidePanel()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        Entity underScroll = Store.CreateEntity(
            new ScrollOffset(),
            new Laid(),
            new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        baseLayer.Entity.AddChild(underScroll);

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugPressed, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode panel = debugLayer.Column().Input();

        Root.Add(new ScrollSystem(_pointer, _pointer));

        // Pointer over non-scrolling debug panel: wheel is stopped and consumed.
        GpuHit.Over(Store, Center, panel.Entity);
        _pointer.Notches = -1;
        Frame();

        Assert.That(underScroll.GetComponent<ScrollOffset>().Value, Is.Zero);
        Assert.That(_pointer.Notches, Is.Zero);

        // A scroll viewport inside the debug panel still receives the wheel.
        Entity innerScroll = Store.CreateEntity(
            new ScrollOffset(),
            new Laid(),
            new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        Entity innerBody = Store.CreateEntity(new Laid { Box = new Rect2(0, 0, 200, 1000) });
        innerScroll.AddChild(innerBody);
        panel.Entity.AddChild(innerScroll);

        _pointer.Notches = -1;
        Frame();

        Assert.That(innerScroll.GetComponent<ScrollOffset>().Value, Is.GreaterThan(0));
        Assert.That(underScroll.GetComponent<ScrollOffset>().Value, Is.Zero);
    }

    [Test]
    public void PanZoomSystemStopsPanWhenOccludedByHigherLayerPanel()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        Entity view = Store.CreateEntity(
            new PanZoom(),
            new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        baseLayer.Entity.AddChild(view);

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugUiTree, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode panel = debugLayer.Column().Input();

        Root.Add(new PanZoomSystem(_pointer));

        GpuHit.Over(Store, Center, panel.Entity);
        _pointer.Current = new PointerInput(Center, false, SecondaryPressed: true);
        Frame();
        _pointer.Current = new PointerInput(Center + new Vector2(50, 30), false, SecondaryPressed: true);
        Frame();

        Assert.That(view.GetComponent<PanZoom>().Pan, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void PressOverOccludingPanelUnfocusesTextEditorAndIgnoresRightClick()
    {
        ITextEntry hostEntry = HostPlatform.TextEntry;
        HostPlatform.TextEntry = new FakeEntry();
        try
        {
            UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
            Entity editor = TextEditors.Create(Store, default, new Rect2(0, 0, 600, 400), "hello world");
            baseLayer.Entity.AddChild(editor);

            UiNode overlayLayer = UiNode.Layer(Store, default, UiLayers.ShaderPreviewFull, new FakeVisualRidFactory());
            UiNode catcher = overlayLayer.Column().Input();

            Root.Add(new InputSystem(_pointer));
            Root.Add(new TextEditorInputSystem(_pointer, _keyboard));
            Root.Add(new TextEditorDrawSystem(HostPlatform.NewCanvas()));
            Frame();

            Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.True);

            // Left press on an occluding surface over the editor unfocuses it without moving the caret.
            _pointer.Current = new PointerInput(Center, true);
            GpuHit.Over(Store, Center, catcher.Entity);
            Frame();

            Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.False);
            Assert.That(editor.GetComponent<TextEditor>().Buffer.Column, Is.EqualTo(0));

            // Right press on the occluding surface does not re-focus the editor.
            _pointer.Current = new PointerInput(Center, false, SecondaryPressed: true);
            GpuHit.Over(Store, Center, catcher.Entity);
            Frame();

            Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.False);
        }
        finally
        {
            HostPlatform.TextEntry = hostEntry;
        }
    }

    [Test]
    public void FocusingTextFieldUnfocusesTextEditor()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        Entity editor = TextEditors.Create(Store, default, new Rect2(0, 0, 400, 300), "code");
        baseLayer.Entity.AddChild(editor);

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugUiTree, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode field = debugLayer.Column().With(new TextField()).Input();

        Root.Add(new InputSystem(_pointer));
        Root.Add(new TextFieldFocusSystem());

        _pointer.Current = new PointerInput(Center, true);
        GpuHit.Over(Store, Center, field.Entity);
        Frame();

        Assert.That(field.Entity.Tags.Has<TextFieldFocused>(), Is.True);
        Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.False);
    }

    [Test]
    public void GripSystemIgnoresGripsOccludedByHigherLayerPanel()
    {
        UiNode handleLayer = UiNode.Layer(Store, default, UiLayers.ShaderPreviewHandles, new FakeVisualRidFactory());
        Entity grip = handleLayer.Grip(40).At(Center).Entity;
        bool taken = false;
        grip.AddSignalHandler<GripTaken>(_ => taken = true);

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugPressed, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode panel = debugLayer.Column().Input();

        Root.Add(new InputSystem(_pointer));
        Root.Add(new UiGripSystem(_pointer));

        _pointer.Current = new PointerInput(Center, false);
        GpuHit.Over(Store, Center, panel.Entity);
        Frame();
        Assert.That(grip.Tags.Has<Hovered>(), Is.False);

        _pointer.Current = new PointerInput(Center, true);
        GpuHit.Over(Store, Center, panel.Entity);
        Frame();
        Assert.That(taken, Is.False);
    }

    [Test]
    public void BoardInputSystemStopsInputWhenOccludedByDebugPanel()
    {
        UiNode baseLayer = UiNode.Layer(Store, default, UiLayers.Base, new FakeVisualRidFactory());
        UiNode boardNode = baseLayer.Column().Box(new Rect2(0, 0, 600, 400));
        var board = new Board();
        var state = new BoardState { Area = new Rect2(0, 0, 600, 400) };
        boardNode.Entity.AddComponent(new UiBoard { Board = board, State = state });

        UiNode debugLayer = UiNode.Layer(Store, default, UiLayers.DebugPressed, new FakeVisualRidFactory()).Tag<DebugUi>();
        UiNode panel = debugLayer.Column().Input();

        Root.Add(new BoardInputSystem(_pointer, _keyboard, _pointer));

        GpuHit.Over(Store, Center, panel.Entity);
        _pointer.Notches = 1;
        _pointer.Current = new PointerInput(Center, true);
        Frame();

        Assert.That(state.Zoom, Is.EqualTo(1f));
        Assert.That(state.Focused, Is.False);
        Assert.That(state.Gesture, Is.EqualTo(BoardGestureKind.None));
    }

    private sealed class ManualToggle : IOverlayToggleSource
    {
        public bool Open;
        public bool IsTogglePressed() => Open;
    }

    private sealed class ScriptedPointer : IPointerInputSource, IWheelSource
    {
        public Vector2 Position;
        public PointerInput Current;
        public int Notches { get; set; }
        public bool Control => false;
        public bool Shift => false;

        public PointerInput Read() => Current.Position == Vector2.Zero && !Current.Pressed && !Current.SecondaryPressed && !Current.Middle
            ? new PointerInput(Position, false)
            : Current;

        public int TakeWheel()
        {
            int n = Notches;
            Notches = 0;
            return n;
        }
    }

    private sealed class FakeKeyboard : IKeyboardState
    {
        public readonly HashSet<Key> Down = [];
        public bool IsPressed(Key key) => Down.Contains(key);
    }

    private sealed class FakeEntry : ITextEntry
    {
        public bool Claimed { get; set; }
        public string Clipboard { get; set; } = "";
        public string TakeTyped() => "";
    }
}
