using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A view's jumps: going to a place in any text, recording the one left, and going back to one just as it was.</summary>
internal sealed class ViewJumps(EditorGroup view, ShaderCodeEditor session, LinkHover link)
{
    /// <summary>Where the caret is and how the text shown is scrolled.</summary>
    public NavigationHistory.Spot Here
    {
        get
        {
            TextEditor editor = view.Editor.GetComponent<TextEditor>();
            Entity shown = view.Shown;
            return new(shown, Texts.IsStack(shown) ? null : Texts.PathOf(shown), editor.Buffer.Line, editor.Buffer.Column, editor.Layout.Scroll, editor.Layout.FirstColumn);
        }
    }

    /// <summary>Goes to a place (a declaration, a usage, a caller), recording where the caret was for Ctrl+Alt+Left, and lights the name there.</summary>
    public void Go(CodePlace place)
    {
        CodeViews.Select(view);
        session.RecordJump();
        if (place.Path is { } path)
            view.Open(new LibraryPlace(path, place.Line, place.Column));
        else
        {
            if (place.Text.IsNull)
                view.ShowGenerated(CodePlace.EngineLabel, XSlang.ModuleOutline.Engine, open: true);
            else if (place.Text != view.Shown)
                view.OpenFile(place.Text);
            view.Place(place.Line, place.Column);
        }

        session.ListProblems();
        TextBuffer landed = Texts.Buffer(view.Shown);
        link.Flash(landed, landed.Line, landed.Column);
    }

    /// <summary>Goes back to a place just as it was left; a module's tab closed since opens again.</summary>
    public void Return(NavigationHistory.Spot spot)
    {
        if (!spot.Text.IsNull)
            view.OpenFile(spot.Text);
        else if (spot.Path is { } path)
            view.Open(new LibraryPlace(path, spot.Line, spot.Column));
        ref TextEditor editor = ref view.Editor.GetComponent<TextEditor>();
        editor.Buffer.Place(spot.Line, spot.Column);
        (editor.Layout.Scroll, editor.Layout.FirstColumn) = (spot.Scroll, spot.FirstColumn);
    }
}
