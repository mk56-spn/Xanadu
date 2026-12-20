module ide.frame;
using ui.ui2d as ui;
using ide.requests as requests;
using ide.code_panel;
using ide.code_tabs as tabs;
using ide.code_status as status;

// The IDE's world (Docs/engine.md §1.4) in the frame-list syntax (Docs/xslang/frame-lists.md). So far it has only the code
// panel's tabs and status bar; the other panels are still to be written (frame-lists.md §9 step 7).

void Frame()
{
    ui.HandleInput();
    tabs.HandleClicks();
    requests.Send();
    tabs.Update();
    status.Update();
    ui.Layout();
}
