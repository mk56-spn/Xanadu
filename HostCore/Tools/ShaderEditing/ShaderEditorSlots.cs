using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The owner's laid-out slots the editor lives in: the code's column (the tab strip and the
/// code go in it), the bar under it, the preview, the column under the preview (the clips,
/// problems, values and key guide go in it) and the divider between. Without <c>Files</c> no row of files is shown, nor tabs for a lone text;
/// without <c>Column</c> the stack's files have no column beside the code (the owner lists them, <see cref="ShaderCodeEditor.FileLooks"/>).
/// </summary>
internal readonly record struct ShaderEditorSlots(UiNode Code, UiNode Bar, UiNode Preview, UiNode Side, UiNode Divider, bool Files = true, bool Column = true);
