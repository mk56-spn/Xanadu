using System.Numerics;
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

/// <summary>Multiple carets: Alt+J and friends add them, and edits, moves and the clipboard happen at each.</summary>
[TestFixture]
public sealed class TextCaretsTests : EcsSystemTest
{
    private static readonly Rect2 Area = new(0, 0, 400, 300);

    private ScriptedPointer _pointer = null!;
    private FakeKeyboard _keyboard = null!;
    private Entry _entry = null!;
    private ITextEntry _hostEntry = null!;

    protected override void OnEcsSetUp()
    {
        _pointer = new ScriptedPointer();
        _keyboard = new FakeKeyboard();
        _entry = new Entry();
        _hostEntry = HostPlatform.TextEntry;
        HostPlatform.TextEntry = _entry;
        Root.Add(new InputSystem(_pointer));
        Root.Add(new TextEditorInputSystem(_pointer, _keyboard));
        Root.Add(new TextEditorDrawSystem(HostPlatform.NewCanvas()));
    }

    [TearDown]
    public void RestoreEntry() => HostPlatform.TextEntry = _hostEntry;

    private void Chord(params Key[] keys)
    {
        _keyboard.Down.Clear();
        foreach (Key k in keys)
            _keyboard.Down.Add(k);
        Frame();
        _keyboard.Down.Clear();
        Frame();
    }

    private void Type(string text)
    {
        _entry.Typed = text;
        Frame();
    }

    private (Entity Editor, TextBuffer Buffer) Editor(string text)
    {
        Entity editor = TextEditors.Create(Store, default, Area, text);
        Frame();
        return (editor, editor.GetComponent<TextEditor>().Buffer);
    }

    [Test]
    public void BufferEditsAtEveryCaretKeepTheOthersInPlace()
    {
        var buffer = new TextBuffer();
        buffer.Load("ab\nab\nab");
        var carets = new TextCarets();
        buffer.Place(0, 1);
        carets.Toggle(buffer, 1, 1);
        carets.Toggle(buffer, 2, 1);
        carets.Each(buffer, (b, _) => b.Insert("XY"));
        Assert.That(buffer.Text, Is.EqualTo("aXYb\naXYb\naXYb"));
        carets.Each(buffer, (b, _) => b.Insert("\n"));
        Assert.That(buffer.Text, Is.EqualTo("aXY\nb\naXY\nb\naXY\nb"));
        Assert.That(carets.Extra, Has.Count.EqualTo(2));
    }

    [Test]
    public void TwoCaretsOnOneLineBothType()
    {
        var buffer = new TextBuffer();
        buffer.Load("a b c");
        var carets = new TextCarets();
        buffer.Place(0, 1);
        carets.Toggle(buffer, 0, 3);
        carets.Each(buffer, (b, _) => b.Insert("!"));
        Assert.That(buffer.Text, Is.EqualTo("a! b! c"));
        carets.Each(buffer, (b, _) => b.Backspace());
        carets.Each(buffer, (b, _) => b.Backspace());
        Assert.That(buffer.Text, Is.EqualTo("  c"));
        Assert.That(carets.Extra, Has.Count.EqualTo(1));
        carets.Each(buffer, (b, _) => b.Backspace());
        Assert.That(buffer.Text, Is.EqualTo(" c"));
        Assert.That(carets.Extra, Is.Empty, "the carets met and became one");
    }

    [Test]
    public void AltJSelectsTheWordThenEachNextPlace()
    {
        (Entity editor, TextBuffer buffer) = Editor("uv = uv * 2;\nfloat a = uv.x;");
        buffer.Place(0, 0);
        Chord(Key.Alt, Key.J);
        Assert.That(buffer.SelectedText, Is.EqualTo("uv"));
        Chord(Key.Alt, Key.J);
        Chord(Key.Alt, Key.J);
        Assert.That(editor.GetComponent<TextEditor>().Carets.Extra, Has.Count.EqualTo(2));

        Type("st");
        Assert.That(buffer.Text, Is.EqualTo("st = st * 2;\nfloat a = st.x;"));
    }

    [Test]
    public void SelectEveryPlaceThenEscGoesBackToOne()
    {
        (Entity editor, TextBuffer buffer) = Editor("x x x");
        buffer.Place(0, 0);
        Chord(Key.Ctrl, Key.Alt, Key.Shift, Key.J);
        Assert.That(editor.GetComponent<TextEditor>().Carets.Extra, Has.Count.EqualTo(2));
        Chord(Key.Escape);
        Assert.That(editor.GetComponent<TextEditor>().Carets.Extra, Is.Empty);
    }

    [Test]
    public void CaretsBelowMoveAndEditTogether()
    {
        (Entity editor, TextBuffer buffer) = Editor("one\ntwo\nthree");
        buffer.Place(0, 0);
        Chord(Key.Ctrl, Key.Alt, Key.Down);
        Chord(Key.Ctrl, Key.Alt, Key.Down);
        Chord(Key.End);
        Type(";");
        Assert.That(buffer.Text, Is.EqualTo("one;\ntwo;\nthree;"));
        Chord(Key.Home);
        Chord(Key.Delete);
        Assert.That(buffer.Text, Is.EqualTo("ne;\nwo;\nhree;"));
    }

    [Test]
    public void CopyJoinsEverySelectionAndPasteSpreadsThemBack()
    {
        (Entity editor, TextBuffer buffer) = Editor("a1 b2 c3");
        buffer.Place(0, 0);
        buffer.Place(0, 2, extend: true);
        Frame();
        editor.GetComponent<TextEditor>().Carets.Toggle(buffer, 0, 5, (0, 3));
        Chord(Key.Ctrl, Key.C);
        Assert.That(_entry.Clipboard, Is.EqualTo("a1\nb2"));
        _entry.Clipboard = "X\nY";
        Chord(Key.Ctrl, Key.V);
        Assert.That(buffer.Text, Is.EqualTo("X Y c3"));
    }

    [Test]
    public void AnotherEditGoesBackToOneCaret()
    {
        (Entity editor, TextBuffer buffer) = Editor("one\ntwo");
        buffer.Place(0, 0);
        Chord(Key.Ctrl, Key.Alt, Key.Down);
        Chord(Key.Ctrl, Key.Y);
        Assert.That(editor.GetComponent<TextEditor>().Carets.Extra, Is.Empty);
        Assert.That(buffer.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnAltDragPutsACaretOnEveryLineCutShortByShortLines()
    {
        (Entity entity, TextBuffer buffer) = Editor("float a;\nint b;\nfloat cc;");
        TextEditorLayout layout = entity.GetComponent<TextEditor>().Layout;
        Vector2 At(int line, int column) => new(layout.TextLeft + column * layout.CharWidth, layout.Area.Position.Y + TextEditorLayout.Inset + line * TextEditorLayout.LineHeight + 10);
        Point(At(0, 6), true);
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((0, 6)), "the press lands");
        Point(At(2, 7), true);
        Point(At(2, 7), false);
        Assert.That(buffer.SelectedText, Is.EqualTo("c"), "the primary caret is on the last line");
        Assert.That(entity.GetComponent<TextEditor>().Carets.Extra, Has.Count.EqualTo(2));
        Type("x");
        Assert.That(buffer.Text, Is.EqualTo("float x;\nint b;x\nfloat xc;"), "a short line gets a caret at its end");
    }

    private void Point(Vector2 at, bool pressed)
    {
        _pointer.Current = new PointerInput(at, pressed, Alt: pressed);
        GpuAnswer.Over(Store, at);
        Frame();
    }

    private sealed class ScriptedPointer : IPointerInputSource
    {
        public PointerInput Current;
        public PointerInput Read() => Current;
    }

    private sealed class FakeKeyboard : IKeyboardState
    {
        public readonly HashSet<Key> Down = [];
        public bool IsPressed(Key key) => Down.Contains(key);
    }

    private sealed class Entry : ITextEntry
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
