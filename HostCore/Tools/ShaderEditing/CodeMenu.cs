using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The code's right-click menu: RENAME (Shift+F6), GO TO DECLARATION (Ctrl+B), SHOW USAGES (Ctrl+Alt+F7)
/// on the name the right press put the caret on, and QUICK FIX (Alt+Enter) for the problem on its line.
/// </summary>
internal static class CodeMenu
{
    private static readonly MenuItem[] Items =
    [
        new("RENAME   Shift+F6"),
        new("GO TO DECLARATION   Ctrl+B"),
        new("SHOW USAGES   Ctrl+Alt+F7"),
        new("QUICK FIX   Alt+Enter"),
    ];

    /// <summary>Has <paramref name="host"/> hear the editor on <paramref name="code"/> and gives it its menu; <paramref name="focus"/> gives it the keys back after a pick.</summary>
    /// <param name="fix">Puts in the first fix on the caret's line; false when there is none.</param>
    public static void Attach(Entity code, SlangEditorHost host, Action focus, Func<bool> fix)
    {
        SlangEditorSignals.Listen(code, host, fix);
        // The menu opens on a right press over a node that takes input.
        code.AddTag<TakesInput>();
        UiNode.Wrap(code).Menu(Items).Entity.OnMenuPicked(item =>
        {
            TextBuffer buffer = code.GetComponent<TextEditor>().Buffer;
            _ = item switch { 0 => host.StartRename(buffer), 1 => host.GoToDeclaration(buffer), 2 => host.ShowUsages(buffer), _ => fix() };
            focus();
        });
    }
}
