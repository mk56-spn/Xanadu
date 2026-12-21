module learn.tree;
using ui.ui2d as ui;
using ui.field as fields;
using ui.tree as tree;
using ui.theme;
using engine.text as text;

// Tree example: folders of files. Click a folder or its arrow to open it, use the arrow keys, type to filter, right-click
// a row or press F2 to rename it.

singleton Window : ui.Column { ui.Box(float2(420, 640), 8); ui.Stack(ui.Vertical, 8, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(750, 220)); }
singleton Picked : ui.Label { ui.Box(float2(0, 28), 6); text.Text(size: 16); }
singleton Built { Entity files; uint count; }

void Start()
{
    cmd.AddChild(Window, Picked);
    uint n = 0;
    n = addFolder(n, "Assets", tree.NoItem, 6, tree.Reveal);
    n = addFolder(n, "Shaders", 0, 4, 0);
    n = addFolder(n, "Songs", tree.NoItem, 300, 0);
    n = addFolder(n, "Docs", tree.NoItem, 9, 0);
    n = addFolder(n, "Tools", tree.NoItem, 5, 0);
    Built.count = n;
    Built.files = tree.addTree(Window, 0, n);
}

/// A folder and `files` files in it, from place `n`. Returns the place after them.
uint addFolder(uint n, Characters name, uint parent, uint files, uint flags)
{
    uint folder = n;
    tree.setItem(0, n, tree.makeItem(name, parent, n + 1, tree.Branch | flags));
    n++;
    for (uint i = 0; i < files; i++, n++) {
        text.Text t = text.makeText(name, 14);
        text.textAdd(t, " file ");
        text.textAdd(t, i + 1);
        text.textAdd(t, ".xs");
        tree.setItem(0, n, tree.makeItem(t, folder, n + 1, tree.Pickable));
    }
    return n;
}

void Frame()
{
    ui.HandleInput();
    fields.HandleInput();
    tree.HandleInput();
    ShowPicked();
    Rename();
    tree.Update();
    ui.Layout();
}

void ShowPicked(tree.TreeChosen c)
{
    text.Text* t = at<text.Text>(Picked);
    text.textClear(*t);
    text.textAdd(*t, c.buttons == 2 ? "Renaming " : "Picked ");
    tree.TreeItem item = tree.itemOf(c.tree, c.item);
    for (uint i = 0; i < 48 && t->count < text.MaxTextChars; i++) {
        uint point = (item.name[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (point == 0) break;
        text.textAddChar(*t, point);
    }
    if (c.buttons == 2) tree.rename(c.tree, c.key);
}

void Rename(tree.TreeRenamed r)
{
    tree.TreeItem item = tree.itemOf(r.tree, r.item);
    item.name[0] = r.name0;
    item.name[1] = r.name1;
    item.name[2] = r.name2;
    tree.setItem(0, r.item, item);
    tree.itemsChanged(r.tree, Built.count);
}
