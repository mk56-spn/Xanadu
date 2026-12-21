module ide.frame;
using ui.ui2d as ui;
using ui.dock as dock;
using ide.requests as requests;
using ide.layout as layout;
using ide.code_panel;
using ide.code_tabs as tabs;
using ide.code_status as status;

// The IDE's world (Docs/engine.md §1.4) in the frame-list syntax (Docs/xslang/frame-lists.md). So far it has the dock with
// every panel's tab, and the code panel's tabs and status bar; the other panels are still to be written (frame-lists.md §1).

void Frame()
{
    ui.HandleInput();
    dock.HandleInput();
    tabs.HandleClicks();
    requests.Send();
    tabs.Update();
    status.Update();
    dock.Update();
    ui.Layout();
    layout.Report();
}
