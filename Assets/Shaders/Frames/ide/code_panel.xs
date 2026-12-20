module ide.code_panel;
using ide.code_singletons;

// Builds the code panel's widget tree (Docs/engine.md §2): the code views (ide.code_tabs) above the status bar
// (ide.code_status).

void Start() { BuildPanel(); }

void BuildPanel(CodePanel panel, CodeViews views, StatusBar bar, StatusText status, CaretPosition caret)
{
    cmd.AddChild(panel, views);
    cmd.AddChild(panel, bar);
    cmd.AddChild(bar, status);
    cmd.AddChild(bar, caret);
}
