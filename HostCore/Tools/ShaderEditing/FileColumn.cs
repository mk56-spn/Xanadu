using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The command the column's arrow carries.</summary>
internal enum FilesFold { Toggle }

/// <summary>
/// A stack's files as a folder tree beside its code, folded away by its arrow. A file's name may hold folders
/// (<c>cards/rules.slang</c>, typed as its name to move it there); pressing a file opens it.
/// </summary>
internal sealed class FileColumn : IDisposable
{
    private const float Width = 200, Folded = 30, RowHeight = 24;
    private const string FolderMark = "/";

    private readonly UiNode _column, _title, _scroll, _fold;
    private readonly UiBuilder _builder;
    private readonly Entity _tree;
    private readonly IDisposable _presses;
    private string _shown = "";
    private string? _picked;
    private bool _folded;

    /// <param name="row">The row the code is in: the column is its first.</param>
    public FileColumn(UiNode row)
    {
        _column = row.Column().Width(Width).Cross(StackCrossAlignment.Stretch).Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs)
            .Fill(EditorChrome.ColumnColour);
        UiNode head = _column.Row().Height(RowHeight).Cross(StackCrossAlignment.Center);
        _title = head.Text("FILES", UiType.Small).DimText().Grow();
        _fold = head.Button("«", UiType.Small).Quiet().Height(RowHeight).Width(Folded - UiMetrics.Space.Xs * 2).Tooltip("Fold the files away");
        _fold.With(UiCommand.Of(FilesFold.Toggle, owner: _column.Entity));
        _presses = UiCommandEvents.OnPressed<FilesFold>(row.Entity.Store, (_, command, _) =>
        {
            if (command.Owner == _column.Entity)
                Fold(!_folded);
        });
        _scroll = _column.Column().Grow().Clip().Cross(StackCrossAlignment.Stretch).Main(StackMainAlignment.Start).With(new ScrollOffset());
        _builder = new UiBuilder(row.Entity.Store, HostPlatform.Visuals).Use(_scroll.Column().Entity);
        _tree = _builder.Tree(Width - UiMetrics.Space.Xs * 2, RowHeight, indent: 14);
        _tree.OnSelected(id =>
        {
            if (!id.EndsWith(FolderMark, StringComparison.Ordinal))
                _picked = id;
        });
    }

    public void Dispose()
    {
        _presses.Dispose();
        UiLayout.DeleteSubtree(_column.Entity);
    }

    /// <summary>The file pressed since the last call; null for none.</summary>
    public string? TakePicked()
    {
        string? picked = _picked;
        _picked = null;
        return picked;
    }

    /// <summary>The tree of these files, the open one selected; rebuilt only when what it shows changes.</summary>
    public void Draw(IReadOnlyList<FileLook> files, string open)
    {
        string shown = open + "|" + string.Join("|", files);
        if (shown == _shown)
            return;
        _shown = shown;

        var items = new List<UiTreeItem>();
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (FileLook file in files.OrderByDescending(file => file.Name.Contains('/')).ThenBy(file => file.Name, StringComparer.Ordinal))
        {
            string[] parts = file.Name.Split('/');
            string? above = null;
            for (int depth = 0; depth < parts.Length - 1; depth++)
            {
                string folder = string.Join('/', parts.Take(depth + 1)) + FolderMark;
                if (folders.Add(folder))
                    items.Add(new UiTreeItem(folder, above, parts[depth] + FolderMark));
                above = folder;
            }

            string problems = file.Errors > 0 ? $" · {file.Errors}✕" : file.Warnings > 0 ? $" · {file.Warnings}!" : "";
            items.Add(new UiTreeItem(file.Name, above, parts[^1] + problems, Tint: StackFileLooks.Colour(file.Role)));
        }

        _builder.SetTreeItems(_tree, items);
        UiTreeControl.Select(_tree, open, raiseChanged: false);
    }

    private void Fold(bool folded)
    {
        _folded = folded;
        _column.Width(folded ? Folded : Width);
        _title.Hidden(folded);
        _scroll.Hidden(folded);
        _fold.Text(folded ? "»" : "«");
    }

    /// <summary>
    /// The code's slot laid out: a stack's files in a column, then a row for the views of the code side by side, and the
    /// graph board that stands in for them.
    /// </summary>
    public static (UiNode Views, StackGraphView Graph, FileColumn? Files) Beside(UiNode slot, bool files)
    {
        if (!files)
            return (slot.Row().Grow(), new StackGraphView(slot), null);
        UiNode row = slot.Row().Grow().Cross(StackCrossAlignment.Stretch);
        var column = new FileColumn(row);
        return (row.Row().Grow(), new StackGraphView(row), column);
    }
}
