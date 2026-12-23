module ide.find;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.field as fields;
using ui.lines as lines;
using ui.theme;
using ide.events;
using ide.components;

// FIND, BREAK WHEN and HISTORY (Docs/engine.md §1.4). FindBar is a row under the game's transport: a condition on the running
// game (Play.combo == 0), < FIND and FIND > to the frame and system after which it last or next became true, BREAK WHEN to
// pause there while the game runs, and words about what was found. HistoryBox is INSPECT's list of a value's changes,
// newest first; a click goes to that change. The host searches (WatchSearch); this asks and shows.

const uint HistoryList = 4;                     // ui.lines' list
/// ideFindAt's flags.
const uint FindBusy = 1, FindArmed = 2, FindBad = 4, FindUsable = 8, FindHistory = 16, FindMore = 32;
const uint WordLabels = 4;

inbox uint ideFindAt[1];
/// What the row says: 64 characters a label, four per uint, low byte first.
inbox uint ideFindWords[64];
/// The condition as typed, 64 characters.
outbox uint ideFindTyped[16];

/// (lines number, line count, title character count, 0), (0, 0, 0, 0).
inbox uint4 ideHistoryAt[2];
inbox uint4 ideHistoryText[8];
inbox lines.Line ideHistoryLines[512];
/// (lines number taken + 1, 1 while the list shows, 0, 0).
outbox uint4 ideHistoryAck[1];

component FindWords { uint label; }
component TitleWords { uint label; }

public singleton FindBar : ui.Column { ui.Hidden; ui.Grow(1); ui.Stack(ui.Vertical, 4, ui.Stretch); }
singleton Asking : ui.Row { ui.Stack(ui.Horizontal, 3, 0.5); }
singleton Condition : fields.TextField { ui.Grow(1); ui.Box(float2(160, 26), 8); ui.Style(ThemeInset, ThemeText, 0); }
singleton Hint : fields.Placeholder { ui.Box(float2(0, 18)); text.makeText("Stop when… Play.combo == 0", 13); }
prefab FindButton : ui.Button { ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); text.Text(size: 13, align: text.TextCentre); }
prefab WordsRow : ui.Row { ui.Hidden; ui.Stack(ui.Horizontal, 4, 0.5); }
prefab WordsPiece : ui.Label { FindWords; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }

public singleton HistoryBox : ui.Column { ui.Hidden; ui.Grow(3); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton HistoryRule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton HistoryHead : ui.Row { ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 4, 0.5); }
singleton HistoryName : ui.Label { ui.Grow(1); ui.Style(ThemeNone, ThemeAccent, 0); text.makeText("History", 13); }
singleton Titles : ui.Column { ui.Box(float2(0, 0), 6); ui.Stack(ui.Vertical, 2, ui.Stretch); }
prefab TitlePiece : ui.Label { TitleWords; ui.Box(float2(0, 18)); ui.ClipText; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }

singleton FindState { Entity rows[2]; Entity changes; uint sent; uint copy; }

/// The bar's buttons, then the history's.
const uint AskingButtons = 4, HistoryButtons = 2;
static const ui.Named Buttons[6] = {
    { FindBack, "< Find" }, { FindOn, "Find >" }, { BreakWhen, "Break when" }, { StopFinding, "Stop" },
    { OlderChanges, "Older" }, { CloseHistory, "Close" }
};

void Start()
{
    cmd.AddChild(FindBar, Asking);
    cmd.AddChild(Asking, Condition);
    cmd.AddChild(Condition, Hint);
    cmd.AddChild(HistoryBox, HistoryRule);
    cmd.AddChild(HistoryBox, HistoryHead);
    cmd.AddChild(HistoryHead, HistoryName);
    cmd.AddChild(HistoryBox, Titles);
    for (uint b = 0; b < AskingButtons + HistoryButtons; b++)
        cmd.SpawnChild(b < AskingButtons ? Asking : HistoryHead, FindButton, Asks(Buttons[b].verb, 0), ui.buttonText(Buttons[b].words, 13));
    for (uint r = 0; r < 2; r++) {
        Entity row = cmd.SpawnChild(FindBar, WordsRow);
        FindState.rows[r] = row;
        for (uint k = 0; k < 2; k++) cmd.SpawnChild(row, WordsPiece, FindWords(r * 2 + k));
    }
    for (uint t = 0; t < 2; t++) cmd.SpawnChild(Titles, TitlePiece, TitleWords(t));
    FindState.changes = lines.addLines(HistoryBox, HistoryList, 96, 18, 13);
}

/// Copies new history lines from the host. Call it before lines.Update.
public void TakeData()
{
    TakeHeader();
    if (FindState.copy != 0) CopyLines();
}

/// Enter in the field finds back, and a click on a change goes to it. Call it after fields.HandleInput and
/// lines.HandleInput, before ide.requests' Send.
public void HandleInput() { HearEnter(); HearChosen(); }

/// The buttons, the words and the list's head follow the host. Call it before ui.Layout.
public void Update() { UpdateBoxes(); UpdateButtons(); UpdateWords(); UpdateTitle(); Report(); }

uint findFlags() { return ideFindAt.count > 0 ? ideFindAt[0] : 0; }

void TakeHeader()
{
    FindState.copy = 0;
    if (ideHistoryAt.count < 2) return;
    uint4 head = ideHistoryAt[0];
    if (head.x + 1 == FindState.sent || ideHistoryLines.count < head.y) return;
    FindState.sent = head.x + 1;
    FindState.copy = 1;
    lines.setCount(FindState.changes, head.y);
}

[Threads(512)]
void CopyLines(uint slot)
{
    if (slot < ideHistoryLines.count) lines.setLine(HistoryList, slot, ideHistoryLines[slot]);
}

void HearEnter()
{
    if (ui.Focus.widget == Condition && (keyPressed(KeyReturn) || keyPressed(KeyPadEnter))) cmd.Emit(Request(FindBack, 1, 0));
}

void HearChosen(lines.LineChosen c)
{
    if (c.lines == FindState.changes && (c.buttons & 1) != 0) cmd.Emit(Request(OpenChange, 1, c.key));
}

void UpdateBoxes()
{
    uint flags = findFlags();
    cmd.Set(FindBar, ui.Hidden, (flags & FindUsable) == 0);
    cmd.Set(HistoryBox, ui.Hidden, (flags & FindHistory) == 0);
    for (uint r = 0; r < 2; r++) cmd.Set(FindState.rows[r], ui.Hidden, wordAt(r * 128) == 0);
}

void UpdateButtons(Entity e, in Asks a, ref ui.Style style, FindButton)
{
    uint flags = findFlags();
    bool busy = (flags & FindBusy) != 0;
    if (a.verb == StopFinding) cmd.Set(e, ui.Hidden, !busy);
    if (a.verb == OlderChanges) cmd.Set(e, ui.Hidden, (flags & FindMore) == 0 || busy);
    if (a.verb == BreakWhen) cmd.Set(e, ui.Selected, (flags & FindArmed) != 0);
    style.textColour = busy && (a.verb == FindBack || a.verb == FindOn) ? ThemeTextMuted : ThemeText;
}

uint wordAt(uint i) { return (i >> 2) < ideFindWords.count ? (ideFindWords[i >> 2] >> ((i & 3) * 8)) & 0xFF : 0; }

void UpdateWords(in FindWords w, ref text.Text t, ref ui.Style style)
{
    text.textClear(t);
    for (uint i = 0; i < 64; i++) {
        uint c = wordAt(w.label * 64 + i);
        if (c == 0) break;
        text.textAddChar(t, c);
    }
    style.textColour = (findFlags() & FindBad) != 0 ? ThemeWarn : ThemeTextDim;
}

/// The title's characters over two labels, cut at a space.
void UpdateTitle(in TitleWords w, ref text.Text t)
{
    uint count = ideHistoryAt.count > 0 ? min(ideHistoryAt[0].z, 128) : 0, cut = min(count, 46);
    if (count > cut) for (uint i = cut; i > 0; i--) if (titleAt(i) == ' ') { cut = i; break; }
    text.textClear(t);
    uint first = w.label == 0 ? 0 : cut < count ? cut + 1 : cut, last = w.label == 0 ? cut : count;
    for (uint i = first; i < last; i++) text.textAddChar(t, titleAt(i));
}

uint titleAt(uint i) { return (ideHistoryText[min(i >> 4, 7)][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

void Report()
{
    text.Text t = Condition.Text;
    for (uint w = 0; w < 16; w++) {
        uint packed = 0;
        for (uint k = 0; k < 4; k++) if (w * 4 + k < t.count) packed |= (text.textGetChar(t, w * 4 + k) & 0xFF) << (k * 8);
        ideFindTyped[w] = packed;
    }
    ideHistoryAck[0] = uint4(FindState.sent, (findFlags() & FindHistory) != 0 ? 1 : 0, 0, 0);
}
