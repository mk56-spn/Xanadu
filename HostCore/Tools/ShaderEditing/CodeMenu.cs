using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The code's right-click menu: RENAME (Shift+F6), GO TO DECLARATION (Ctrl+B), GO TO TYPE (Ctrl+Shift+B), SHOW USAGES (Alt+F7) and CALL
/// HIERARCHY (Ctrl+Alt+H) on the name the right press put the caret on; the refactors (Ctrl+Alt+V, Ctrl+Alt+N,
/// Ctrl+Alt+M) on the selection a right press inside keeps, or the caret; and FIXES AND REFACTORS (Alt+Enter), the list
/// of both for the caret's line.
/// </summary>
internal static class CodeMenu
{
    private static readonly MenuItem[] Items =
    [
        new("RENAME   Shift+F6"),
        new("GO TO DECLARATION   Ctrl+B"),
        new("GO TO TYPE   Ctrl+Shift+B"),
        new("SHOW USAGES   Alt+F7"),
        new("CALL HIERARCHY   Ctrl+Alt+H"),
        new("EXTRACT VARIABLE   Ctrl+Alt+V"),
        new("INLINE VARIABLE   Ctrl+Alt+N"),
        new("EXTRACT FUNCTION   Ctrl+Alt+M"),
        new("MOVE TO OWN FILE"),
        new("FIXES AND REFACTORS   Alt+Enter"),
    ];

    /// <summary>Has <paramref name="host"/> and <paramref name="assists"/> hear the editor on <paramref name="code"/> and gives it its menu; <paramref name="focus"/> gives it the keys back after a pick.</summary>
    public static void Attach(Entity code, SlangEditorHost host, CodeAssists assists, Action focus)
    {
        SlangEditorSignals.Listen(code, host, assists);
        // The menu opens on a right press over a node that takes input.
        code.AddTag<TakesInput>();
        UiNode.Wrap(code).Menu(Items).Entity.OnMenuPicked(item =>
        {
            TextBuffer buffer = code.GetComponent<TextEditor>().Buffer;
            _ = item switch
            {
                0 => host.StartRename(buffer),
                1 => host.Follow(buffer, Following.Declaration),
                2 => host.Follow(buffer, Following.Type),
                3 => host.ShowUsages(buffer),
                4 => assists.ShowCallers(buffer),
                5 => assists.ExtractVariable(buffer),
                6 => assists.InlineVariable(buffer),
                7 => assists.ExtractFunction(buffer),
                8 => assists.MoveToOwnFile(buffer),
                _ => assists.OpenActions(buffer),
            };
            focus();
        });
    }
}
