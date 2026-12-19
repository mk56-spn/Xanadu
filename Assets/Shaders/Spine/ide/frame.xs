module ide.frame;
use ui.ui2d as ui;
use ide.asks as asks;
use ide.code_panel;
use ide.code_tabs as tabs;
use ide.code_status as status;

// The IDE's own world (Docs/engine.md §1.4), in the frame-list syntax (Docs/xslang/frame-lists.md). Only the code
// panel's chrome is written in it so far; the other panels join as they are written fresh (frame-lists.md §9 step 7).

void Frame()
{
    ui.React();             // the pointer and keys become presses on the widgets
    tabs.TakePresses();     // a tab, its cross, SPLIT or CLOSE pressed: an Ask each
    asks.Send();            // the asks out to the host, numbered
    tabs.Show();            // the strips say what the host sent
    status.Show();          // so does the status bar
    ui.Layout();            // sized, placed and hit-boxed; drawn after the frame
}
