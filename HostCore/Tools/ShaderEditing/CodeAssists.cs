using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What <see cref="CodeAssists"/> asks of its view: the text's undo, the problems' fixes at the caret, the texts, going places and saying why not.</summary>
/// <param name="Fixes">The fixes of the problems on the caret's line, each with what puts it in.</param>
/// <param name="Texts">The stack's files and the text shown, for the call hierarchy.</param>
internal readonly record struct AssistParts(
    Func<TextHistory> History,
    Func<List<(string Title, Func<bool> Apply)>> Fixes,
    Func<(List<Entity> Files, Entity Shown)> Texts,
    Action<CodePlace> Jump,
    Action<string> Notify,
    Action<string, string>? AddFile = null);

/// <summary>
/// The code's assists beyond completion: signature help (Ctrl+P, <see cref="SignaturePopup"/>), the Alt+Enter list of
/// what can be done at the caret (the problems' fixes, then the refactors that apply), the refactors on their own keys
/// (Ctrl+Alt+V extract variable, Ctrl+Alt+N inline variable, Ctrl+Alt+M extract function; each one undo step) and
/// Call Hierarchy (Ctrl+Alt+H, <see cref="CallHierarchyList"/>). The lists share one box (<see cref="CodeListPopup"/>):
/// Up/Down choose, Enter picks, Right and Left open and close a caller's branch, Esc or a press outside closes it.
/// It hears the editor's keys before <see cref="SlangEditorHost"/>, giving way to the completion list and Show Usages.
/// </summary>
internal sealed class CodeAssists(SlangEditorHost host, CompletionPopup completion, UsagesPopup usages, SignaturePopup signature,
    CodeListPopup list, AssistParts parts)
{
    private enum Showing { Actions, Callers }

    private Showing _showing;
    private List<(string Title, Func<bool> Do)> _actions = [];
    private readonly CallHierarchyList _callers = new();

    public SignaturePopup Signature => signature;
    public CodeListPopup List => list;

    /// <summary>Closes the boxes (another text was put in the editor).</summary>
    public void Dismiss()
    {
        signature.Dismiss();
        list.Dismiss();
    }

    public bool TakeKey(TextBuffer buffer, Key key, bool shift, bool ctrl, bool alt)
    {
        if (list.Open && !ctrl && !alt && TakeListKey(buffer, key, shift))
            return true;
        bool ctrlAlt = ctrl && alt && !shift;
        if (alt && !ctrl && !shift && key is Key.Enter or Key.KpEnter)
            return OpenActions(buffer);
        if (ctrlAlt && key == Key.H)
            return ShowCallers(buffer);
        if (ctrlAlt && key == Key.V)
            return ExtractVariable(buffer);
        if (ctrlAlt && key == Key.N)
            return InlineVariable(buffer);
        if (ctrlAlt && key == Key.M)
            return ExtractFunction(buffer);
        if (ctrl && !alt && !shift && key == Key.P)
        {
            signature.Request();
            return true;
        }

        if (key == Key.Escape && signature.Open && !completion.Open && !usages.Open && !host.IsRenaming)
        {
            signature.Dismiss();
            return true;
        }

        return false;
    }

    private bool TakeListKey(TextBuffer buffer, Key key, bool shift)
    {
        switch (key)
        {
            case Key.Escape:
                list.Dismiss();
                return true;
            case Key.Up or Key.Down or Key.Pageup or Key.Pagedown when !shift:
                list.Move(key switch { Key.Up => -1, Key.Down => 1, Key.Pageup => -10, _ => 10 });
                return true;
            case Key.Enter or Key.KpEnter or Key.Tab when !shift:
                Pick(buffer, list.Selected);
                return true;
            case Key.Right or Key.Left when !shift && _showing == Showing.Callers:
                list.Rows(_callers.Rows, _callers.Toggle(list.Selected, key == Key.Right));
                return true;
        }

        return false;
    }

    /// <summary>A press on a list row picks it (on a caller's mark, opens or closes its branch); a press outside closes the list.</summary>
    public bool TakePress(TextBuffer buffer, Vector2 point)
    {
        if (list.Click(point) is not { } hit)
            return false;
        if (hit.Row < 0)
            return list.Open;
        if (_showing == Showing.Callers && hit.OnMark)
            list.Rows(_callers.Rows, _callers.Toggle(hit.Row));
        else
            Pick(buffer, hit.Row);
        return true;
    }

    private void Pick(TextBuffer buffer, int row)
    {
        list.Dismiss();
        if (_showing == Showing.Callers)
            parts.Jump(_callers.Place(row));
        else if (row < _actions.Count)
            _actions[row].Do();
    }

    /// <summary>Alt+Enter: lists what can be done at the caret, the problems' fixes first; says so when there is nothing.</summary>
    public bool OpenActions(TextBuffer buffer)
    {
        host.Settle(buffer);
        _actions = [.. parts.Fixes()];
        var rows = _actions.Select(fix => new CodeListRow(0, "!", fix.Title, "fix")).ToList();
        if (!host.ReadOnly)
        {
            void Offer(string title, string keys, Func<bool> run)
            {
                _actions.Add((title, run));
                rows.Add(new CodeListRow(0, "»", title, keys));
            }

            if (buffer.HasSelection && SlangRefactors.ExtractVariable(buffer.Lines, buffer.Selection.Start, buffer.Selection.End) is not null)
                Offer(SlangRefactors.ExtractVariableTitle, "Ctrl+Alt+V", () => ExtractVariable(buffer));
            if (Inline(buffer) is not null)
                Offer(SlangRefactors.InlineVariableTitle, "Ctrl+Alt+N", () => InlineVariable(buffer));
            if (buffer.HasSelection && SlangExtractFunction.For(buffer.Lines, buffer.Selection.Start, buffer.Selection.End).Refactor is not null)
                Offer(SlangExtractFunction.Title, "Ctrl+Alt+M", () => ExtractFunction(buffer));
            if (MovePlan(buffer).Plan is { } move)
                Offer($"Move {move.Name} to {move.FileName}", "", () => MoveToOwnFile(buffer));
        }

        if (rows.Count == 0)
        {
            parts.Notify("Nothing to fix or refactor here");
            return true;
        }

        _showing = Showing.Actions;
        list.Show("Actions", buffer.HasSelection ? "on the selection" : $"line {buffer.Line + 1}", rows, buffer);
        return true;
    }

    /// <summary>Ctrl+Alt+H: the callers of the function at the caret (or round it), each opened to its own callers.</summary>
    public bool ShowCallers(TextBuffer buffer)
    {
        host.Settle(buffer);
        (List<Entity> files, Entity shown) = parts.Texts();
        if (!_callers.Start(files, shown))
        {
            parts.Notify("Put the caret on a function, or in one, to see what calls it");
            return true;
        }

        if (_callers.Rows.Count == 0)
        {
            parts.Notify($"Nothing calls {_callers.Name}");
            return true;
        }

        _showing = Showing.Callers;
        list.Show($"Callers of {_callers.Name}", "Right opens · Enter goes", _callers.Rows, buffer);
        return true;
    }

    public bool ExtractVariable(TextBuffer buffer)
    {
        if (Refused("Select an expression to extract", buffer, selection: true))
            return true;
        if (SlangRefactors.ExtractVariable(buffer.Lines, buffer.Selection.Start, buffer.Selection.End) is not { } done)
        {
            parts.Notify("The selection isn't a whole expression inside a function");
            return true;
        }

        Apply(done, buffer);
        host.StartRename(buffer);
        return true;
    }

    public bool InlineVariable(TextBuffer buffer)
    {
        if (Refused("", buffer, selection: false))
            return true;
        if (Inline(buffer) is not { } done)
        {
            parts.Notify("Put the caret on a local that is given its value once, where it is declared");
            return true;
        }

        Apply(done, buffer);
        return true;
    }

    public bool ExtractFunction(TextBuffer buffer)
    {
        if (Refused("Select the statements to extract", buffer, selection: true))
            return true;
        (SlangRefactor? done, string? refused) = SlangExtractFunction.For(buffer.Lines, buffer.Selection.Start, buffer.Selection.End);
        if (done is null)
        {
            parts.Notify(refused ?? "Those statements can't be extracted");
            return true;
        }

        Apply(done, buffer);
        host.StartRename(buffer);
        return true;
    }

    public bool MoveToOwnFile(TextBuffer buffer)
    {
        if (Refused("", buffer, selection: false))
            return true;
        if (parts.AddFile is null)
        {
            parts.Notify("This view has no stack to add a file to");
            return true;
        }

        (MoveToFilePlan? plan, string? refused) = MovePlan(buffer);
        if (plan is null)
        {
            parts.Notify(refused ?? "Can't move this declaration to its own file");
            return true;
        }

        Apply(new SlangRefactor(SlangMoveToFile.Title, [plan.Removal]), buffer);
        parts.AddFile(plan.FileName, plan.Content);
        parts.Notify($"Moved {plan.Name} to {plan.FileName}");
        return true;
    }

    private (MoveToFilePlan? Plan, string? Refused) MovePlan(TextBuffer buffer)
    {
        if (parts.AddFile is null)
            return (null, null);
        (List<Entity> files, Entity shown) = parts.Texts();
        if (!Texts.IsStack(shown))
            return (null, "Only declarations in a stack file can move to their own file");
        return SlangMoveToFile.For(buffer.Lines, buffer.Line, Texts.Label(shown), files.Select(Texts.Label));
    }

    /// <summary>Inline variable on the name at the caret: no selection, or one that is just that name.</summary>
    private static SlangRefactor? Inline(TextBuffer buffer) =>
        !buffer.HasSelection || buffer.SelectedText.Trim() is { Length: > 0 } name && name.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? SlangRefactors.InlineVariable(buffer.Lines, buffer.Line, buffer.Column)
            : null;

    /// <summary>Whether a refactor can't start: the text is read-only, or it wants a selection there isn't (said why).</summary>
    private bool Refused(string noSelection, TextBuffer buffer, bool selection)
    {
        host.Settle(buffer);
        if (host.ReadOnly)
            parts.Notify("This text is read-only");
        else if (selection && !buffer.HasSelection)
            parts.Notify(noSelection);
        else
            return false;
        return true;
    }

    /// <summary>Puts a refactor's edits in as one undo step, from the end back, then the caret where it says.</summary>
    private void Apply(SlangRefactor refactor, TextBuffer buffer)
    {
        TextHistory history = parts.History();
        history.Hold();
        foreach (SlangEdit edit in refactor.Edits.OrderByDescending(edit => edit.Line).ThenByDescending(edit => edit.From))
        {
            buffer.Place(edit.Line, edit.From);
            buffer.Place(edit.EndLine >= 0 ? edit.EndLine : edit.Line, edit.To, extend: true);
            buffer.Insert(edit.Text);
        }

        history.LetGo();
        if (refactor.Caret is { } caret)
            buffer.Place(caret.Line, caret.Column);
    }

    /// <summary>An assist run once the tool is up and the caret placed (<c>--assist=</c>, for shots): its key's name.</summary>
    public static string? StartRequested { get; set; }

    /// <summary>Where the selection the start assist works on ends (<c>--select-to=</c>), from the caret.</summary>
    public static (int Line, int Column)? StartSelectTo { get; set; }

    /// <summary>Text typed at the caret once the tool is up (<c>--type=</c>, for shots), a letter at a time as from the keyboard; a tab takes the completion list's choice.</summary>
    public static string? StartTyped { get; set; }

    /// <summary>The frames between two letters of <see cref="StartTyped"/>: a fast typist's.</summary>
    private const int LetterEvery = 30;

    private int _letterIn = LetterEvery;

    private void TypeStart(TextBuffer buffer)
    {
        if (StartTyped is not { Length: > 0 } typed || PreviewHandles.StartCaret is not null || --_letterIn > 0)
            return;
        _letterIn = LetterEvery;
        if (typed[0] == '\t')
            completion.Accept(buffer);
        else
            (Xanadu.Ui.Systems.HostPlatform.TextEntry as Input.HostTextInput)?.Type(typed[0]);
        StartTyped = typed[1..];
    }

    /// <summary>Once a frame: signature help follows the caret, the list closes once the text or caret moves.</summary>
    public void Follow(TextBuffer buffer, SlangCompletions? completions, bool edited)
    {
        if (completions is not null)
            TypeStart(buffer);
        if (StartRequested is { } requested && PreviewHandles.StartCaret is null && completions is not null)
        {
            StartRequested = null;
            if (StartSelectTo is { } to)
                buffer.Place(to.Line, to.Column, extend: true);
            _ = requested switch
            {
                "signature" => TakeKey(buffer, Key.P, false, true, false),
                "callers" => ShowCallers(buffer),
                "extract-variable" => ExtractVariable(buffer),
                "inline-variable" => InlineVariable(buffer),
                "extract-function" => ExtractFunction(buffer),
                "follow" => host.Follow(buffer, Following.Declaration),
                "follow-type" => host.Follow(buffer, Following.Type),
                "back" => host.Ide.Navigate?.Invoke(-1) == true,
                "move-to-file" => MoveToOwnFile(buffer),
                _ => OpenActions(buffer),
            };
        }

        signature.Follow(buffer, completions, edited, host.IsRenaming);
        list.Follow(buffer);
    }

    /// <summary>Where signature help is drawn, for what is drawn after it to keep clear of.</summary>
    public Rect2? Hint => signature.Box;

    /// <summary>Signature help over the call, the list under the caret.</summary>
    public void Draw(Rect2? caret, TextBuffer buffer)
    {
        signature.Draw(caret, buffer.Line, buffer.Column);
        list.Draw(caret);
    }
}
