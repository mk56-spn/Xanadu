using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Has a <see cref="SlangEditorHost"/> answer a text editor's signals, so the plain editor becomes the Slang one.</summary>
internal static class SlangEditorSignals
{
    public static void Listen(Entity code, SlangEditorHost host, CodeAssists assists)
    {
        code.GetComponent<TextEditor>().LineComment = "//";
        var history = new HistoryMarks(code.Store);
        code.AddSignalHandler<TextVersionDue>(signal =>
        {
            ref TextEditor editor = ref signal.Entity.GetComponent<TextEditor>();
            editor.OwnerVersion = HashCode.Combine(host.Version, history.Version(editor.Buffer));
        });
        code.AddSignalHandler<TextPrepare>(signal =>
        {
            host.Prepare(signal.Event.Buffer, signal.Event.Boxed, signal.Event.Lit, signal.Event.Bands);
            host.Completion.MarkTemplate(signal.Event.Buffer, signal.Event.Boxed, signal.Event.Lit);
        });
        code.AddSignalHandler<TextEdited>(signal => host.Completion.Template.Follow(signal.Event.Buffer));
        code.AddSignalHandler<TextDecorate>(signal =>
        {
            host.Decorate(signal.Event.Buffer, signal.Event.Line, signal.Event.Decor);
            history.Decorate(signal.Event.Buffer, signal.Event.Line, signal.Event.Decor);
        });
        code.AddSignalHandler<TextIndentRequested>(signal => signal.Entity.SetIndent(host.IndentFor(signal.Event.Buffer, signal.Event.Line)));
        code.AddSignalHandler<TextKey>(signal =>
        {
            TextKey key = signal.Event;
            if (assists.TakeKey(key.Buffer, key.Key, key.Shift, key.Ctrl, key.Alt) || host.TakeKey(key.Buffer, key.Key, key.Shift, key.Ctrl, key.Alt)
                || !host.ReadOnly && host.Completion.TakeTemplateKey(key.Buffer, key.Key, key.Shift, key.Ctrl, key.Alt))
                signal.Entity.Take();
        });
        code.AddSignalHandler<TextTyped>(signal =>
        {
            if (host.TakeTyped(signal.Event.Buffer, signal.Event.Text))
                signal.Entity.Take();
        });
        code.AddSignalHandler<TextPressed>(signal =>
        {
            if (assists.TakePress(signal.Event.Buffer, signal.Event.Point) || host.TakePress(signal.Event.Buffer, signal.Event.Point))
                signal.Entity.Take();
        });
        code.AddSignalHandler<TextCtrlClicked>(signal =>
        {
            if (host.Follow(signal.Event.Buffer, Following.Declaration))
                signal.Entity.Take();
        });
    }
}
