module ide.headings;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;

// A panel's heading: its name, then the panel's own buttons and readouts, over a line of ink.

public prefab PanelHead : ui.Row { ui.Box(float2(0, 30), 0); ui.Stack(ui.Horizontal, 2, 0.5); ui.Border(ThemeEdge, ui.Bottom); }
prefab PanelTitle : ui.Label { ui.Style(ThemeNone, ThemeTextBright, 0); }

/// Adds a panel's name to its heading. What is added next is at the right.
public void addTitle(Entity head, Characters name)
{
    cmd.SpawnChild(head, PanelTitle, text.makeText(name, 13, text.TextLeft, text.SansSemibold));
    cmd.SpawnChild(head, ui.Widget, ui.Grow(1));
}
