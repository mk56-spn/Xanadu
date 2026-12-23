module ide.explorer;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.tree as tree;
using ui.theme;
using ide.headings as headings;
using ide.events;
using ide.components;
using ide.game_state;

// The EXPLORER panel (Docs/engine.md §1.4): the open project as a tree (ui.tree), the EXPLORER tab's content. The host sends
// the project's places as tree items (`ideFiles`, only when they change, numbered by `ideFilesAt`): its own packages' folders
// and stacks, then DEPENDENCIES with the packages it uses, the open stack opened out to its files.
//
// A left click (or Enter) on a stack or a file asks to open it (Explore). A right click opens the row's menu: NEW STACK, NEW
// FOLDER, RENAME and DELETE on a folder or a stack; NEW FILE, RENAME and REMOVE on a file. DELETE and REMOVE ask again in a
// submenu. RENAME edits the name in its row, and Enter asks Rename with the name typed in `ideNamed`. The head's + STACK,
// + FOLDER and + FILE ask with the row selected. Every ask carries the row's key, which the host turns back into its place.

/// The explorer's tree among the world's (ui.tree's TreeView.which).
const uint FilesTree = 0;
/// The host's flags on an item, past ui.tree's: its menu is a place's (a folder or a stack) or a file's.
public const uint MenuPlace = 256, MenuFile = 512;

/// The project's places as tree items, sent when they change. ideFilesAt: (number of the list, how many items).
inbox tree.TreeItem ideFiles[4096];
inbox uint4 ideFilesAt[1];
/// The number of the list last taken, + 1: the host sends the list until it hears it.
outbox uint4 ideFilesAck[1];
/// The newest name typed into a row (48 characters, as TreeItem's), then (renames so far, the item's key, 0, 0).
outbox uint4 ideNamed[4];

public singleton Explorer : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : headings.PanelHead { }

singleton ExplorerState {
    Entity files;           // the tree
    Entity menus[2];        // a place's, a file's
    uint sent;              // the number of the list last taken, + 1
    uint copy;              // 1 in the frame a new list is copied
    uint menuKey;           // the key of the row a menu was opened on
    uint menuAsked;         // the menu to open, + 1
    uint renamed;           // 1 in the frame a row was renamed
    uint4 named[4];         // what ideNamed says
    uint focus;             // last frame's GameState.focus
}

/// A head button: what it asks, with the row selected.
component AsksWithSelected { uint verb; }
prefab HeadButton : ui.Button { ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); text.Text(size: 13, align: text.TextCentre); }

static const ui.Named HeadButtons[3] = { { NewStack, "+ Stack" }, { NewFolder, "+ Folder" }, { NewFile, "+ File" } };
/// What a place's menu holds, then a file's; and what each has last, which asks again.
const uint PlaceItems = 3, FileItems = 2;
static const ui.Named MenuItems[5] = {
    { NewStack, "New stack" }, { NewFolder, "New folder" }, { Rename, "Rename" },
    { NewFile, "New file" }, { Rename, "Rename" }
};
static const ui.Named Removals[2] = { { DeletePlace, "Delete" }, { RemoveFile, "Remove" } };

void Start() { Build(); }

void Build()
{
    cmd.AddChild(Explorer, Head);
    headings.addTitle(Head, "Files");
    for (uint b = 0; b < 3; b++) cmd.SpawnChild(Head, HeadButton, AsksWithSelected(HeadButtons[b].verb), ui.buttonText(HeadButtons[b].words, 13));
    ExplorerState.files = tree.addTree(Explorer, FilesTree);

    for (uint m = 0; m < 2; m++) {
        Entity opened = cmd.Spawn(menu.ContextMenu, OwnMenu);
        ExplorerState.menus[m] = opened;
        for (uint i = m == 0 ? 0 : PlaceItems; i < (m == 0 ? PlaceItems : PlaceItems + FileItems); i++) menu.addItem(opened, MenuItems[i].verb, MenuItems[i].words);
        menu.addItem(menu.addSubmenu(opened, Removals[m].words), Removals[m].verb, "Yes, go on");
    }
}

/// Copies a new list from the host into the tree. Call it before tree.HandleInput.
public void TakeFiles()
{
    TakeList();
    if (ExplorerState.copy != 0) { CopyFiles(); CountFiles(); }
}

/// Turns the tree's picks, the menus' choices, the head's clicks and renames into requests. Call it after tree.HandleInput
/// and menu.HandleInput, before ide.requests' Send.
public void HandleInput() { HearChosen(); OpenMenu(); HearMenu(); AskWithSelected(); HearRenamed(); CheckFocus(); Acknowledge(); }

void TakeList()
{
    ExplorerState.copy = 0;
    if (ideFilesAt.count == 0) return;
    uint4 list = ideFilesAt[0];
    if (list.x + 1 == ExplorerState.sent || ideFiles.count < list.y) return;
    ExplorerState.sent = list.x + 1;
    ExplorerState.copy = 1;
}

[Threads(4096)]
void CopyFiles(uint i) { if (i < ideFiles.count) tree.setItem(FilesTree, i, ideFiles[i]); }

void CountFiles() { tree.itemsChanged(ExplorerState.files, ideFilesAt[0].y); }

void HearChosen(tree.TreeChosen c)
{
    if (c.tree != ExplorerState.files) return;
    tree.TreeItem item = tree.itemOf(c.tree, c.item);
    if ((c.buttons & 1) != 0) {
        if ((item.flags & tree.Pickable) != 0) cmd.Emit(Request(Explore, 1, item.key));
        return;
    }
    uint asked = (item.flags & MenuPlace) != 0 ? 1 : (item.flags & MenuFile) != 0 ? 2 : 0;
    if ((c.buttons & 2) == 0 || asked == 0) return;
    ExplorerState.menuKey = item.key;
    ExplorerState.menuAsked = asked;
}

void OpenMenu()
{
    uint asked = ExplorerState.menuAsked;
    ExplorerState.menuAsked = 0;
    if (asked != 0) menu.openContextMenu(ExplorerState.menus[asked - 1], ExplorerState.files, Pointer.position);
}

void HearMenu()
{
    Entity chosenFrom = menu.MenuState.menu;
    uint verb = menu.MenuState.value;
    if (verb == 0 || chosenFrom != ExplorerState.menus[0] && chosenFrom != ExplorerState.menus[1]) return;
    if (verb == Rename) tree.rename(ExplorerState.files, ExplorerState.menuKey);
    else cmd.Emit(Request(verb, 1, ExplorerState.menuKey));
}

void AskWithSelected(in AsksWithSelected a, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0) cmd.Emit(Request(a.verb, 1, tree.selectedKey(ExplorerState.files)));
}

void HearRenamed(tree.TreeRenamed r)
{
    if (r.tree != ExplorerState.files) return;
    cmd.Emit(Request(Rename, 1, r.key));
    ExplorerState.named[0] = r.name0;
    ExplorerState.named[1] = r.name1;
    ExplorerState.named[2] = r.name2;
    ExplorerState.named[3].y = r.key;
    ExplorerState.renamed = 1;
}

void CheckFocus()
{
    uint focus = game().focus;
    if (focus == FocusText && ExplorerState.focus != FocusText) tree.letGo(ExplorerState.files);
    ExplorerState.focus = focus;
}

void Acknowledge()
{
    if (ExplorerState.renamed != 0) ExplorerState.named[3].x++;
    ExplorerState.renamed = 0;
    for (uint i = 0; i < 4; i++) ideNamed[i] = ExplorerState.named[i];
    ideFilesAck[0] = uint4(ExplorerState.sent, 0, 0, 0);
}
