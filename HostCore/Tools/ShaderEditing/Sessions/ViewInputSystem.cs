using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's views of the code, before its editor runs: their popups follow the boxes the GPU laid out, the view
/// with the keys is <see cref="Xanadu.Core.Selected"/>, each answers its question and takes its tab presses, and SPLIT,
/// CLOSE and Ctrl+\ add or take away a view (<see cref="CodeViews"/>).
/// </summary>
internal sealed class ViewInputSystem : QuerySystem<SessionEditor>
{
    private readonly MoonWorks.Input.Inputs _inputs;

    public ViewInputSystem(MoonWorks.Input.Inputs inputs)
    {
        _inputs = inputs;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());
    }

    protected override void OnUpdate()
    {
        // Answering opens and closes tabs and views, structural changes: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
        {
            if (session.GetComponent<SessionEditor>().Code is { } code)
                Step(code);
        }
    }

    private void Step(ShaderCodeEditor code)
    {
        List<EditorGroup> views = CodeViews.Of(code.Session);
        foreach (EditorGroup view in views)
            view.Follow();
        if (views.Find(view => view.Focused) is { } focused)
            CodeViews.Select(focused);

        bool splits = CodeViews.Row(code.Session).GetComponent<ViewRow>().Splits;
        foreach (EditorGroup view in views)
        {
            view.PollDialog(_inputs);
            (bool split, bool close) = view.TakeView();
            if (split)
                CodeViews.Split(code);
            else if (close)
                CodeViews.Close(view);
        }

        if (!splits)
            return;
        if (CodeViews.StartSplit && UiLayout.Box(CodeViews.Row(code.Session)).Size.X > 0)
        {
            CodeViews.StartSplit = false;
            CodeViews.Split(code);
        }

        if (_inputs.Keyboard.IsDown(MoonWorks.Input.KeyCode.LeftControl) && _inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Backslash))
            CodeViews.Split(code);
    }
}
