using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's chrome, last: the status bar (the caret and <see cref="CompileStatus"/>), the problems under the
/// preview, the stale note over it, the values, and the key guide, which gives way a line at a time from its end so
/// the values keep room.
/// </summary>
internal sealed class ChromeSystem : QuerySystem<SessionEditor, PreviewPlace, CompileStatus, CompileState, GuideLines>
{
    public ChromeSystem() => Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());

    protected override void OnUpdate()
    {
        // Showing the problems makes and deletes their rows, structural changes: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
        {
            if (session.GetComponent<SessionEditor>().Code is { } code)
                Show(session, code);
        }
    }

    private static void Show(Entity session, ShaderCodeEditor code)
    {
        var laps = TickLaps.Start();
        EditorChrome chrome = code.Chrome;
        chrome.Place(session.GetComponent<PreviewPlace>().Box);
        code.Tuning.Follow();
        FitGuide(session, code, chrome);

        (string words, Color colour, int line, int column) = StatusOf(session, code);
        CompileState state = session.GetComponent<CompileState>();
        (bool ever, string? doing) = (state.EverCompiled, state.Doing);
        chrome.Show(new EditorState(
            line, column, words, colour,
            PreviewStale: code.PreviewSeen && (Exists(code, SlangSeverity.Error) || !ever),
            PreviewNote: doing is not null ? doing : ever ? "showing the last version that compiled" : state.Running is not null ? "compiling" : "nothing has compiled yet",
            code.ShownProblems, code.Offered));
        laps.Lap("chrome: bar, problems, guide");
    }

    /// <summary>The status bar's text, colour, and caret position for <paramref name="session"/>.</summary>
    public static (string Text, Color Colour, int Line, int Column) StatusOf(Entity session, ShaderCodeEditor code)
    {
        TextBuffer buffer = Texts.Buffer(code.ShownTab);
        CompileStatus status = session.GetComponent<CompileStatus>();
        (string words, Color colour) = session.GetComponent<CompileState>().Doing is { } doing ? (doing, UiRole.TextMuted) : (status.Text, status.Colour);
        if (DeviceRecovery.Notice is { } recovery)
        {
            words = words.Length == 0 ? recovery : $"{recovery} · {words}";
            if (colour != UiRole.Bad)
                colour = UiRole.Warn;
        }
        return (words, colour, buffer.Line, buffer.Column);
    }

    /// <summary>The key guide's lines that fit under the values, its node sized to them when that changed.</summary>
    private static void FitGuide(Entity session, ShaderCodeEditor code, EditorChrome chrome)
    {
        float room = UiLayout.Box(code.Rest.Entity).Size.Y - EditorChrome.ProblemsHeight - ShaderCodeEditor.TuningPad * 2
                     - EditorChrome.MinTuningRows * EditorChrome.RowHeight;
        int lines = chrome.HelpFitting(room);
        ref GuideLines shown = ref session.GetComponent<GuideLines>();
        if (lines == shown.Value)
            return;
        shown.Value = lines;
        code.Guide.Height(EditorChrome.HelpHeight(lines));
        chrome.ShowHelp(lines);
    }

    private static bool Exists(ShaderCodeEditor code, SlangSeverity severity)
    {
        foreach (SlangProblem problem in code.ShownProblems)
        {
            if (problem.Severity == severity)
                return true;
        }

        return false;
    }
}
