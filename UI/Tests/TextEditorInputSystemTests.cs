using System.Collections.Generic;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class TextEditorInputSystemTests : EcsSystemTest
{
    private static readonly Rect2 Area = new(0, 0, 400, 300);

    private ScriptedPointer _pointer = null!;
    private FakeKeyboard _keyboard = null!;
    private FakeEntry _entry = null!;
    private ITextEntry _hostEntry = null!;

    protected override void OnEcsSetUp()
    {
        _pointer = new ScriptedPointer();
        _keyboard = new FakeKeyboard();
        _entry = new FakeEntry();
        _hostEntry = HostPlatform.TextEntry;
        HostPlatform.TextEntry = _entry;
        Root.Add(new InputSystem(_pointer));
        Root.Add(new TextEditorInputSystem(_pointer, _keyboard));
        Root.Add(new TextEditorDrawSystem(HostPlatform.NewCanvas()));
    }

    [TearDown]
    public void RestoreEntry() => HostPlatform.TextEntry = _hostEntry;

    [Test]
    public void TypingGoesIntoTheFocusedEditorAndClaimsTheKeyboard()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "ab");
        Frame();
        _entry.Typed = "x";
        Frame();

        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        Assert.That(buffer.Text, Is.EqualTo("xab"));
        Assert.That(editor.GetComponent<TextEditor>().Frame.Edited, Is.True);
        Assert.That(_entry.Claimed, Is.True);
    }

    [Test]
    public void APressOutsideUnfocusesAndReleasesTheKeyboard()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "ab");
        Frame();
        _pointer.Current = new PointerInput(new Vector2(600, 50), true);
        GpuAnswer.Over(Store, new Vector2(600, 50));
        Frame();
        _entry.Typed = "x";
        Frame();

        Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.False);
        Assert.That(editor.GetComponent<TextEditor>().Buffer.Text, Is.EqualTo("ab"));
        Assert.That(_entry.Claimed, Is.False);
    }

    [Test]
    public void APressInsidePlacesTheCaretAndFocuses()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "hello");
        editor.RemoveTag<TextEditorFocused>();
        // Drawn once, so there are rows to hit.
        Frame();
        float x = editor.GetComponent<TextEditor>().Layout.TextLeft + 3 * editor.GetComponent<TextEditor>().Layout.CharWidth;
        _pointer.Current = new PointerInput(new Vector2(x, TextEditorLayout.Inset + 5), true);
        GpuAnswer.Over(Store, new Vector2(x, TextEditorLayout.Inset + 5));
        Frame();

        Assert.That(editor.Tags.Has<TextEditorFocused>(), Is.True);
        Assert.That(editor.GetComponent<TextEditor>().Buffer.Column, Is.EqualTo(3));
    }

    [Test]
    public void APressOnTheOverviewRulerScrollsThereAndADragFollows()
    {
        Entity editor = TextEditors.Create(Store, default, Area, string.Join('\n', new string[200]));
        Frame();
        TextEditorLayout layout = editor.GetComponent<TextEditor>().Layout;
        Rect2 strip = TextEditorView.Ruler(Area);
        var middle = new Vector2(strip.Position.X + strip.Size.X / 2, strip.Position.Y + strip.Size.Y / 2);
        _pointer.Current = new PointerInput(middle, true);
        GpuAnswer.Over(Store, middle);
        Frame();

        Assert.That(layout.Scroll, Is.EqualTo(100 - layout.VisibleRows / 2));
        Assert.That(editor.GetComponent<TextEditor>().Buffer.Line, Is.Zero, "the caret stays where it was");

        _pointer.Current = new PointerInput(new Vector2(middle.X, strip.Position.Y), true);
        Frame();
        Assert.That(layout.Scroll, Is.Zero);
    }

    [Test]
    public void CtrlZUndoesARunOfTyping()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "");
        // Typing is taken once the keyboard is claimed, which the first frame does.
        Frame();
        foreach (string c in new[] { "a", "b", "c" })
        {
            _entry.Typed = c;
            Frame();
        }

        // Moving the caret ends the run.
        _keyboard.Down.Add(Key.Left);
        Frame();
        _keyboard.Down.Clear();
        _keyboard.Down.Add(Key.Ctrl);
        _keyboard.Down.Add(Key.Z);
        Frame();

        Assert.That(editor.GetComponent<TextEditor>().Buffer.Text, Is.EqualTo(""));
        Assert.That(editor.GetComponent<TextEditor>().Frame.SteppedHistory, Is.True);
    }

    [Test]
    public void TheOwnerTakesKeysFirst()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "ab");
        int taken = 0;
        editor.AddSignalHandler<TextKey>(signal =>
        {
            if (signal.Event.Key != Key.Enter)
                return;
            taken++;
            signal.Entity.Take();
        });
        _keyboard.Down.Add(Key.Enter);
        Frame();

        Assert.That(taken, Is.EqualTo(1));
        Assert.That(editor.GetComponent<TextEditor>().Buffer.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void CtrlSlashCommentsOnlyWhereTheTextHasLineComments()
    {
        Entity plain = TextEditors.Create(Store, default, Area, "ab");
        _keyboard.Down.Add(Key.Ctrl);
        _keyboard.Down.Add(Key.Slash);
        Frame();
        Assert.That(plain.GetComponent<TextEditor>().Buffer.Text, Is.EqualTo("ab"));

        plain.DeleteEntity();
        _keyboard.Down.Clear();
        Frame();
        Entity code = TextEditors.Create(Store, default, Area, "ab");
        code.GetComponent<TextEditor>().LineComment = "//";
        _keyboard.Down.Add(Key.Ctrl);
        _keyboard.Down.Add(Key.Slash);
        Frame();
        Assert.That(code.GetComponent<TextEditor>().Buffer.Text, Is.EqualTo("// ab"));
    }

    [Test]
    public void AReadOnlyEditorRefusesEditsButStillMoves()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "ab");
        editor.GetComponent<TextEditor>().ReadOnly = true;
        Frame();
        _entry.Typed = "x";
        Frame();
        Assert.That(editor.GetComponent<TextEditor>().Frame.Refused, Is.True);

        _keyboard.Down.Add(Key.Right);
        Frame();
        _keyboard.Down.Clear();
        _keyboard.Down.Add(Key.Backspace);
        Frame();

        TextEditor after = editor.GetComponent<TextEditor>();
        Assert.That(after.Buffer.Text, Is.EqualTo("ab"));
        Assert.That(after.Buffer.Column, Is.EqualTo(1));
        Assert.That(after.Frame.Refused, Is.True);
    }

    private sealed class ScriptedPointer : IPointerInputSource
    {
        public PointerInput Current;

        public PointerInput Read() => Current;
    }

    private sealed class FakeKeyboard : IKeyboardState
    {
        public readonly HashSet<Key> Down = new();

        public bool IsPressed(Key key) => Down.Contains(key);
    }

    private sealed class FakeEntry : ITextEntry
    {
        public string Typed = "";

        public bool Claimed { get; set; }

        public string TakeTyped()
        {
            string typed = Typed;
            Typed = "";
            return typed;
        }

        public string Clipboard { get; set; } = "";
    }
}
