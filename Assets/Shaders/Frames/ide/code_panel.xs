module ide.code_panel;
using ide.code_singletons;

// Builds the code panel's widget tree (Docs/engine.md §2): the code views (ide.code_tabs) above the status bar
// (ide.code_status).

void Start() { BuildPanel(); }

void BuildPanel()
{
    cmd.AddChild(CodePanel, CodeViews);
    cmd.AddChild(CodePanel, StatusBar);
    cmd.AddChild(StatusBar, StatusText);
    cmd.AddChild(StatusBar, CaretPosition);
}
