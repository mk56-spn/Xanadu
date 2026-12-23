using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using MoonWorks.Input;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The Manual section (<c>ide.manual</c>). It opens on the page that explains what the caret is in, and keeps the page beside
/// the reader's own code: its rows (<see cref="ManualView"/>) are made again when the page, what is typed, the code or the
/// dragged number changes. It runs the page's example (<see cref="ManualStage"/>) and does what a clicked row is for.
/// </summary>
internal sealed class ManualSystem : BaseSystem, IDisposable
{
    /// <summary>Pixels of dragging that change a number by a fiftieth of what it was written as.</summary>
    private const float DragStep = 3;

    private readonly EntityStore _store;
    private readonly IdeWorld _world;
    private readonly ShaderToolLayout _ui;
    private readonly PerfTracker _timings;
    private readonly Inputs _inputs;
    private readonly ManualStage _stage;
    private ManualBook? _book;
    private ManualView? _view;
    private string _page = "", _typed = "", _drawn = "";
    private string? _asked;
    private (string? Stack, int Texts, List<ManualFile> Files) _project = (null, -1, []);
    private float _dragged, _dragFrom, _soon;
    private uint _dragCount, _pageNumber;
    private int _changes = -1;
    private bool _shown;

    public ManualSystem(EntityStore store, IdeWorld world, ShaderToolLayout ui, PerfTracker timings, Inputs inputs, CanvasRenderer renderer, Handle root, int z)
    {
        (_store, _world, _ui, _timings, _inputs) = (store, world, ui, timings, inputs);
        _stage = new ManualStage(renderer, root, z);
    }

    /// <summary>Does what the row of <paramref name="key"/> is for (<c>OpenManual</c>).</summary>
    public void Choose(uint key)
    {
        if (_view is { } view && key >= 1 && key <= view.Actions.Count)
            view.Actions[(int)key - 1]();
    }

    /// <summary>Opens the Manual on <paramref name="page"/>, or on what the caret is in.</summary>
    public void Open(string? page = null)
    {
        _asked = page;
        _shown = false;
        _ui.Shows.Enqueue(IdeSlot.Manual);
    }

    public void Render(MoonWorks.Graphics.CommandBuffer commands) => _stage.Render(commands);

    protected override void OnUpdateGroup()
    {
        IdeManualLink link = _world.Manual;
        Entity session = Session.Of(_store);
        if (!link.Shows || session.GetComponent<SessionEditor>().Code is not { } code)
        {
            _shown &= link.Shows;
            _stage.Update(null, null, null, default, _inputs, default, false, 0);
            return;
        }
        // The pages are read again when one is saved, so writing the Manual shows as it is written.
        if (_book is null || (!_shown && _changes != ShaderStacks.Store.Changes))
        {
            _changes = ShaderStacks.Store.Changes;
            _view = new ManualView(_book = new ManualBook(), new ManualDoes(Turn, GoTo, OpenName, Copy, PutIn, Edit, () => _stage.Paused = !_stage.Paused, _stage.Restart));
        }
        ManualDeclaration? caret = Caret(session, code);
        if (!_shown)
            Turn(_asked ?? caret?.Page ?? "first");
        (_shown, _asked) = (true, null);
        if (_typed != link.Typed)
            (_typed, _pageNumber) = (link.Typed, _pageNumber + 1);

        Drag(link);
        Build(link, caret, code.ShownProblems.Where(problem => problem.Severity == SlangSeverity.Error).Select(problem => (SlangProblem?)problem).FirstOrDefault());
        Rect2? page = _world.Place(IdeSlot.Manual);
        ManualExample? example = _view!.Example;
        (Vector2 pointer, bool over) = _world.PointerNow;
        _stage.Dragged = _dragged;
        _stage.Update(example?.Name, example is null ? null : _view.Program(example), page, Page(), _inputs, pointer, over, Tick.deltaTime);
    }

    /// <summary>The page's column on the window: an example scrolled past its edge is cut off there.</summary>
    private Rect2 Page()
    {
        Rect2 area = UiLayout.Box(_ui.IdeArea.Entity);
        const float top = 104;      // the page's margin, its masthead and the space below that (ide.page)
        return new Rect2(area.Position + new Vector2(0, top), area.Size - new Vector2(0, top + 48));
    }

    private void Drag(IdeManualLink link)
    {
        ManualProgram? program = _view?.Example is { } example ? _view.Program(example) : null;
        if (program?.Drag is null)
            return;
        if (link.Drag.Count != _dragCount)
            (_dragCount, _dragFrom) = (link.Drag.Count, _dragged);
        if (link.Drag.Held)
            _dragged = _dragFrom + link.Drag.Distance / DragStep * MathF.Max(MathF.Abs(program.DragValue) / 50, 0.001f);
    }

    private void Build(IdeManualLink link, ManualDeclaration? caret, SlangProblem? problem)
    {
        _soon -= Tick.deltaTime;
        string ms = caret is null ? "" : $"{PassMs(caret.Entry.Name):0.000}";
        // What the caret's system takes moves every frame: it is shown again twice a second.
        string now = $"{_page}|{_typed}|{_dragged:0.####}|{_stage.Paused}|{_stage.Problem}|{caret?.File.Label}|{caret?.Header}|{caret?.Entry.Line}|{_project.Texts}|{_pageNumber}|{problem?.Message}";
        if (now == _drawn && (_soon > 0 || ms.Length == 0))
            return;
        (_drawn, _soon) = (now, 0.5f);
        string? example = _view!.Example?.Name;
        var reader = new ManualReader(_project.Files, caret, problem, PassMs, Xanadu.Core.FrameTarget.BudgetMs);
        _view.Build(_page, _typed, reader, _dragged, _stage.Paused, _stage.Problem);
        if (_view.Example is { } shown && shown.Name != example)
        {
            // Another example: its number starts as it is written.
            _dragged = _dragFrom = _view.Program(shown).DragValue;
            _view.Build(_page, _typed, reader, _dragged, _stage.Paused, null);
        }
        link.Picture = _view.Picture;
        link.Show(_view.Columns, _pageNumber);
    }

    private double? PassMs(string name) =>
        _timings.Snapshot().Find(pass => pass.Name.EndsWith("/" + name, StringComparison.Ordinal) || pass.Name.EndsWith("." + name, StringComparison.Ordinal))?.SmoothedMs;

    /// <summary>The declaration the caret is in, in the file with the keys, and the project's files as they are now, unsaved edits and all.</summary>
    private ManualDeclaration? Caret(Entity session, ShaderCodeEditor code)
    {
        List<Entity> texts = Texts.StackFiles(session);
        string? stack = Session.Stack(session) is { IsNull: false } open ? Shelf.PathOf(open) : null;
        int version = texts.Sum(text => Texts.Buffer(text).Version) + texts.Count * 100003;
        if (_project.Stack != stack || _project.Texts != version)
        {
            // The project's own files: those in the package of the open one, not the libraries it uses.
            string own = texts.Count == 0 ? "" : Folder(Texts.Label(code.Main));
            _project = (stack, version, [.. texts.Where(text => Folder(Texts.Label(text)) == own).Select(text => ManualFile.Of(Texts.Label(text), Texts.Buffer(text).Text))]);
        }
        Entity shown = code.ShownTab;
        TextBuffer buffer = Texts.Buffer(shown);
        ManualFile? file = _project.Files.Find(f => f.Label == Texts.Label(shown));
        return file is not null && SlangOutline.At(file.Outline, buffer.Line) is { } entry ? new ManualDeclaration(file, entry) : null;
    }

    private static string Folder(string label) => label.Split('/')[0];

    private void Turn(string page) => (_page, _pageNumber) = (page, _pageNumber + 1);

    private void GoTo(string file, int line)
    {
        _ui.Shows.Enqueue(IdeSlot.Code);
        Session.Of(_store).EmitSignal(new GoToPlace(file, line + 1));
    }

    private void OpenName(LibraryName name)
    {
        _ui.Shows.Enqueue(IdeSlot.Code);
        Session.Of(_store).EmitSignal(new GoToText(null, 0, 0, new LibraryPlace(name.Path, name.Line, 0)));
    }

    private void Copy(string code) => Xanadu.Ui.Systems.HostPlatform.TextEntry.Clipboard = code;

    private void PutIn(ManualProgram program)
    {
        if (Session.Of(_store).GetComponent<SessionEditor>().Code is not { } editor || Texts.IsReadOnly(editor.ShownTab))
            return;
        TextBuffer buffer = Texts.Buffer(editor.ShownTab);
        // What the file has already, such as its own Frame, stays as it is and isn't put in twice.
        HashSet<string> has = [.. SlangOutline.Find(buffer.Text).Select(entry => entry.Name)];
        ManualFile example = ManualFile.Of("", program.Whole);
        string added = string.Join('\n', example.Lines.Where((_, line) => SlangOutline.At(example.Outline, line) is not { } entry || !has.Contains(entry.Name)));
        added = System.Text.RegularExpressions.Regex.Replace(added.Trim(), @"\n{3,}", "\n\n");
        // Its usings go under the file's module line.
        string[] missing = [.. program.Usings.Where(line => !buffer.Lines.Contains(line))];
        if (missing.Length > 0)
        {
            int module = Math.Max(0, buffer.Lines.ToList().FindIndex(line => line.StartsWith("module ")));
            buffer.Place(module, buffer.Lines[module].Length);
            buffer.Insert("\n" + string.Join('\n', missing));
        }
        int last = buffer.Lines.Count - 1;
        buffer.Place(last, buffer.Lines[last].Length);
        if (added.Length > 0)
            buffer.Insert("\n" + added + "\n");
        _ui.Shows.Enqueue(IdeSlot.Code);
        editor.Focus();
    }

    private void Edit(string stack)
    {
        _ui.Shows.Enqueue(IdeSlot.Code);
        Shelf.Places(_store).EmitSignal(new OpenStack(stack));
    }

    public void Dispose() => _stage.Dispose();
}
