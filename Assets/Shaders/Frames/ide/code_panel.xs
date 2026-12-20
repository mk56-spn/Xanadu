module ide.code_panel;
using ide.code_singletons;

// The code panel's tree (Docs/engine.md §2): its views (ide.code_tabs fills them) over its status bar (ide.code_status).

void Start() { BuildPanel(); }

void BuildPanel(CodePanel panel, CodeViews views, StatusBar bar, StatusWords words, CaretPlace place)
{
    cmd.AddChild(panel, views);
    cmd.AddChild(panel, bar);
    cmd.AddChild(bar, words);
    cmd.AddChild(bar, place);
}
