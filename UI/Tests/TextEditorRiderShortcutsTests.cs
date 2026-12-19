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
public sealed class TextEditorRiderShortcutsTests : EcsSystemTest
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

    private void Chord(params Key[] keys)
    {
        _keyboard.Down.Clear();
        foreach (Key k in keys)
            _keyboard.Down.Add(k);
        Frame();
        _keyboard.Down.Clear();
        Frame();
    }

    [Test]
    public void CtrlYDeletesCurrentLineAndUndoRestoresIt()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "one\ntwo\nthree");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(1, 2);
        Frame();

        Chord(Key.Ctrl, Key.Y);
        Assert.That(buffer.Text, Is.EqualTo("one\nthree"));
        Assert.That(buffer.Line, Is.EqualTo(1));

        Chord(Key.Ctrl, Key.Z);
        Assert.That(buffer.Text, Is.EqualTo("one\ntwo\nthree"));

        Chord(Key.Ctrl, Key.Shift, Key.Z);
        Assert.That(buffer.Text, Is.EqualTo("one\nthree"));
    }

    [Test]
    public void CtrlDDuplicatesLineOrSelection()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "alpha\nbeta");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(0, 2);
        Frame();

        Chord(Key.Ctrl, Key.D);
        Assert.That(buffer.Text, Is.EqualTo("alpha\nalpha\nbeta"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((1, 2)));

        // Duplicate selection
        buffer.Place(2, 0);
        buffer.Place(2, 2, extend: true);
        Chord(Key.Ctrl, Key.D);
        Assert.That(buffer.Text, Is.EqualTo("alpha\nalpha\nbebeta"));
        Assert.That(buffer.SelectedText, Is.EqualTo("be"));
    }

    [Test]
    public void AltShiftUpAndDownMovesLines()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "first\nsecond\nthird");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(1, 3);
        Frame();

        Chord(Key.Alt, Key.Shift, Key.Up);
        Assert.That(buffer.Text, Is.EqualTo("second\nfirst\nthird"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((0, 3)));

        Chord(Key.Alt, Key.Shift, Key.Down);
        Assert.That(buffer.Text, Is.EqualTo("first\nsecond\nthird"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((1, 3)));
    }

    [Test]
    public void ShiftEnterAndCtrlAltEnterStartNewLinesWithoutSplitting()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "    hello world");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(0, 6);
        Frame();

        Chord(Key.Shift, Key.Enter);
        Assert.That(buffer.Lines, Is.EqualTo(new[] { "    hello world", "    " }));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((1, 4)));

        buffer.Place(0, 8);
        Chord(Key.Ctrl, Key.Alt, Key.Enter);
        Assert.That(buffer.Lines, Is.EqualTo(new[] { "    ", "    hello world", "    " }));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((0, 4)));
    }

    [Test]
    public void CtrlCAndCtrlXOperateOnWholeLineWhenNoSelection()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "one\ntwo");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(0, 1);
        Frame();

        Chord(Key.Ctrl, Key.C);
        Assert.That(_entry.Clipboard, Is.EqualTo("one\n"));
        Assert.That(buffer.Text, Is.EqualTo("one\ntwo"));

        Chord(Key.Ctrl, Key.X);
        Assert.That(_entry.Clipboard, Is.EqualTo("one\n"));
        Assert.That(buffer.Text, Is.EqualTo("two"));
    }

    [Test]
    public void CtrlWExtendsAndCtrlShiftWShrinksSelection()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "foo(bar + baz)");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(0, 5); // inside "bar"
        Frame();

        Chord(Key.Ctrl, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("bar"));

        Chord(Key.Ctrl, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("bar + baz"));

        Chord(Key.Ctrl, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("(bar + baz)"));

        Chord(Key.Ctrl, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("foo(bar + baz)"));

        Chord(Key.Ctrl, Key.Shift, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("(bar + baz)"));

        Chord(Key.Ctrl, Key.Shift, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("bar + baz"));

        Chord(Key.Ctrl, Key.Shift, Key.W);
        Assert.That(buffer.SelectedText, Is.EqualTo("bar"));
    }

    [Test]
    public void JoinLinesBlockCommentToggleCaseAndReformatWork()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "void f()\n{\nint x = 1;\n}");
        editor.AddSignalHandler<TextIndentRequested>(signal =>
        {
            int line = signal.Event.Line;
            signal.Entity.SetIndent(line == 2 ? 4 : 0);
        });
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        Frame();

        // Ctrl+Alt+L reformats indentation
        Chord(Key.Ctrl, Key.Alt, Key.L);
        Assert.That(buffer.Lines[2], Is.EqualTo("    int x = 1;"));

        // Ctrl+Shift+U toggles case on word at caret
        buffer.Place(2, 5); // "int"
        Chord(Key.Ctrl, Key.Shift, Key.U);
        Assert.That(buffer.SelectedText, Is.EqualTo("INT"));
        Chord(Key.Ctrl, Key.Shift, Key.U);
        Assert.That(buffer.SelectedText, Is.EqualTo("int"));

        // Ctrl+Shift+/ wraps and unwraps selection in /*...*/
        Chord(Key.Ctrl, Key.Shift, Key.Slash);
        Assert.That(buffer.SelectedText, Is.EqualTo("/*int*/"));
        Chord(Key.Ctrl, Key.Shift, Key.Slash);
        Assert.That(buffer.SelectedText, Is.EqualTo("int"));

        // Ctrl+Shift+J joins current line with next
        buffer.Place(0, 0);
        Chord(Key.Ctrl, Key.Shift, Key.J);
        Assert.That(buffer.Lines[0], Is.EqualTo("void f() {"));
    }

    [Test]
    public void FoldingBlockBoundsAndFileHomeEndWork()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "void a() {\n    x();\n}\nvoid b() {\n    y();\n}");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        buffer.Place(1, 4);
        Frame();

        // Ctrl+- folds block, Ctrl+= opens it
        Chord(Key.Ctrl, Key.Minus);
        Assert.That(editor.GetComponent<TextEditor>().Layout.Folds(buffer).IsFolded(0), Is.True);
        Chord(Key.Ctrl, Key.Equal);
        Assert.That(editor.GetComponent<TextEditor>().Layout.Folds(buffer).IsFolded(0), Is.False);

        // Ctrl+Shift+- folds all, Ctrl+Shift+= opens all
        Chord(Key.Ctrl, Key.Shift, Key.Minus);
        Assert.That(editor.GetComponent<TextEditor>().Layout.Folds(buffer).Folded, Has.Count.EqualTo(2));
        Chord(Key.Ctrl, Key.Shift, Key.Equal);
        Assert.That(editor.GetComponent<TextEditor>().Layout.Folds(buffer).Folded, Is.Empty);

        // Ctrl+] / Ctrl+[ jumps to block end / start
        buffer.Place(1, 4);
        Chord(Key.Ctrl, Key.Bracketright);
        Assert.That(buffer.Line, Is.EqualTo(2));
        Chord(Key.Ctrl, Key.Bracketleft);
        Assert.That(buffer.Line, Is.EqualTo(0));

        // Ctrl+End / Ctrl+Home jumps to file end / start
        Chord(Key.Ctrl, Key.End);
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((5, 1)));
        Chord(Key.Ctrl, Key.Home);
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((0, 0)));
    }

    [Test]
    public void CtrlAltPlusAndMinusZoomTheCodeAndCtrlZeroResetsIt()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "void a() {\n    x();\n}");
        TextBuffer buffer = editor.GetComponent<TextEditor>().Buffer;
        Frame();

        Chord(Key.Ctrl, Key.Alt, Key.Equal);
        Chord(Key.Ctrl, Key.Alt, Key.Equal);
        Assert.That(editor.GetComponent<TextSize>().Value, Is.EqualTo(TextEditorView.Zoom(TextEditorView.DefaultSize, 2)));
        Assert.That(editor.GetComponent<TextEditor>().Layout.Folds(buffer).Folded, Is.Empty, "zooming doesn't fold");

        Chord(Key.Ctrl, Key.Alt, Key.Minus);
        Assert.That(editor.GetComponent<TextSize>().Value, Is.EqualTo(TextEditorView.Zoom(TextEditorView.DefaultSize, 1)));

        Chord(Key.Ctrl, Key.Key0);
        Assert.That(editor.GetComponent<TextSize>().Value, Is.EqualTo(TextEditorView.DefaultSize));
        Assert.That(editor.GetComponent<TextEditor>().Layout.FontSize, Is.EqualTo(TextEditorView.DefaultSize));
    }

    [Test]
    public void RiderOwnerShortcutsAreForwardedAndRespectReadOnly()
    {
        Entity editor = TextEditors.Create(Store, default, Area, "float x = 1;");
        var seen = new List<(Key Key, bool Shift, bool Ctrl, bool Alt)>();
        editor.AddSignalHandler<TextKey>(signal =>
        {
            TextKey k = signal.Event;
            seen.Add((k.Key, k.Shift, k.Ctrl, k.Alt));
            signal.Entity.Take();
        });
        Frame();

        Chord(Key.Shift, Key.F6);
        Chord(Key.Ctrl, Key.B);
        Chord(Key.Alt, Key.Enter);
        Chord(Key.F2);
        Chord(Key.Shift, Key.F2);
        Chord(Key.Ctrl, Key.Space);
        Chord(Key.Ctrl, Key.F4);
        Chord(Key.Ctrl, Key.Shift, Key.M);
        Chord(Key.Alt, Key.Left);
        Chord(Key.Ctrl, Key.Alt, Key.Left);
        Chord(Key.Ctrl, Key.Alt, Key.F7);
        Chord(Key.Alt, Key.F7);

        Assert.That(seen, Is.EqualTo(new[]
        {
            (Key.F6, true, false, false),
            (Key.B, false, true, false),
            (Key.Enter, false, false, true),
            (Key.F2, false, false, false),
            (Key.F2, true, false, false),
            (Key.Space, false, true, false),
            (Key.F4, false, true, false),
            (Key.M, true, true, false),
            (Key.Left, false, false, true),
            (Key.Left, false, true, true),
            (Key.F7, false, true, true),
            (Key.F7, false, false, true),
        }));

        // In ReadOnly mode, navigation still forwards (Ctrl+B, Ctrl+Alt+Left, Ctrl+Alt+F7) while Shift+F6 is refused.
        seen.Clear();
        editor.GetComponent<TextEditor>().ReadOnly = true;
        Chord(Key.Ctrl, Key.B);
        Chord(Key.Ctrl, Key.Alt, Key.Left);
        Chord(Key.Ctrl, Key.Alt, Key.F7);
        Assert.That(seen, Has.Count.EqualTo(3));

        seen.Clear();
        _keyboard.Down.Add(Key.Shift);
        _keyboard.Down.Add(Key.F6);
        Frame();
        Assert.That(seen, Is.Empty);
        Assert.That(editor.GetComponent<TextEditor>().Frame.Refused, Is.True);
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

    private sealed class FakeEntry : ITextEntry
    {
        public string Typed = "";
        public bool Claimed { get; set; }
        public string TakeTyped() { string typed = Typed; Typed = ""; return typed; }
        public string Clipboard { get; set; } = "";
    }
}
