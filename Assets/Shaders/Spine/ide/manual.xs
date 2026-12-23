module ide.manual;
using engine.text as text;
using ui.ui2d as ui;
using ui.field as fields;
using ui.document as document;
using ui.theme;
using ide.components;
using ide.events;

// The Manual (Docs/engine.md §1.4): the book's contents under a field to say what you want to do, the page, and the same thing
// in your own code. The host reads the pages, lays out their rows (ideManualRows, ideManualPieces, numbered by ideManualAt) and
// runs the page's example where Picture is. A clicked row asks for what the host gave its key (OpenManual).

const uint Contents = 0, Reading = 1, Yours = 2, Columns = 3;
const uint PicturePlace = 10;

/// (rows' number, page's number, 0, 0), then for each column (first row, rows, first piece, pieces).
inbox uint4 ideManualAt[4];
inbox document.Row ideManualRows[1152];
inbox document.Piece ideManualPieces[3456];
/// Where on the page the example runs: left, top, width, height; width 0 without one.
inbox float4 ideManualPicture[1];
inbox float4 ideManualInks[16];
/// (rows' number taken + 1, 1 while the Manual shows, dragged number's key + 1, drags so far), (distance dragged as bits, 0, 0, 0).
outbox uint4 ideManualState[2];
/// What is typed in the field, four characters per uint.
outbox uint4 ideManualTyped[4];

public singleton Manual : ui.Row { ui.Grow(1); ui.Hidden; ui.Box(float2(0, 0), half2(0, 24)); ui.Stack(ui.Horizontal, 32, ui.Stretch); }
singleton ContentsColumn : ui.Column { ui.Box(float2(272, 0)); ui.Stack(ui.Vertical, 20, ui.Stretch); }
singleton PageColumn : ui.Column { ui.Box(float2(880, 0)); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton YoursColumn : ui.Column { ui.Box(float2(576, 0)); ui.Stack(ui.Vertical, 0, ui.Stretch); }
public singleton Wanted : fields.TextField { ui.Box(float2(0, 34), 8); ui.Style(ThemeInset, ThemeText, 0); text.Text(size: 15); }
singleton WantedHint : fields.Placeholder { ui.Box(float2(0, 20)); text.makeText("What do you want to do?", 15); }
/// Moves with the page, which is behind it. The host draws the example here.
singleton Picture : ui.Widget { HostPlace(PicturePlace); ui.Position; ui.Hidden; }

singleton ManualState { Entity documents[3]; uint sent; uint copy; uint page; }

void Start()
{
    cmd.AddChild(Manual, ContentsColumn);
    cmd.AddChild(Manual, PageColumn);
    cmd.AddChild(Manual, YoursColumn);
    cmd.AddChild(ContentsColumn, Wanted);
    cmd.AddChild(Wanted, WantedHint);
    ManualState.documents[Contents] = document.addDocument(ContentsColumn, Contents);
    Entity page = document.addDocument(PageColumn, Reading);
    ManualState.documents[Reading] = page;
    ManualState.documents[Yours] = document.addDocument(YoursColumn, Yours);
    cmd.AddChild(page, Picture);
}

/// Copies new rows from the host. Call it before document.HandleInput.
public void TakeData()
{
    TakeHeader();
    if (ManualState.copy != 0) { CopyRows(); CopyPieces(); }
    TakeInks();
}

/// Asks for what a clicked row is for. Call it after document.HandleInput and before ide.requests' Send.
public void HandleInput() { HearChosen(); }

/// Places the example's picture. Call it before ui.Layout.
public void Update() { PlacePicture(); }

/// Call it after ui.Layout.
public void Report() { WriteState(); }

void TakeHeader()
{
    ManualState.copy = 0;
    if (ideManualAt.count < 4) return;
    uint4 head = ideManualAt[0];
    if (head.x + 1 == ManualState.sent || ideManualRows.count == 0 || ideManualPieces.count == 0) return;
    ManualState.sent = head.x + 1;
    ManualState.copy = 1;
    for (uint c = 0; c < Columns; c++) document.setCount(ManualState.documents[c], ideManualAt[1 + c].y);
    if (head.y != ManualState.page) {
        document.scrollToTop(ManualState.documents[Reading]);
        document.scrollToTop(ManualState.documents[Yours]);
    }
    ManualState.page = head.y;
}

[Threads(1152)]
void CopyRows(uint i)
{
    for (uint c = 0; c < Columns; c++) {
        uint4 part = ideManualAt[1 + c];
        if (i >= part.x && i < part.x + part.y && i < ideManualRows.count) document.setRow(c, i - part.x, ideManualRows[i]);
    }
}

[Threads(3456)]
void CopyPieces(uint i)
{
    for (uint c = 0; c < Columns; c++) {
        uint4 part = ideManualAt[1 + c];
        if (i >= part.z && i < part.z + part.w && i < ideManualPieces.count) document.setPiece(c, i - part.z, ideManualPieces[i]);
    }
}

void TakeInks() { for (uint i = 0; i < 16 && i < ideManualInks.count; i++) document.Inks.colours[i] = ideManualInks[i]; }

void HearChosen(document.RowChosen c) { if ((c.buttons & 1) != 0) cmd.Emit(Request(OpenManual, 1, c.key)); }

void PlacePicture()
{
    float4 place = ideManualPicture.count > 0 ? ideManualPicture[0] : float4(0, 0, 0, 0);
    cmd.Set(Picture, ui.Hidden, place.z <= 0);
    Picture.Position.offset = place.xy - float2(0, get<ui.Scroll>(ManualState.documents[Reading]).offset);
    Picture.Box.minSize = place.zw;
}

void WriteState()
{
    bool shows = Manual.Box.order != 0;
    ideManualState[0] = uint4(ManualState.sent, shows ? 1 : 0, document.NumberDrag.key, document.NumberDrag.count);
    ideManualState[1] = uint4(asuint(document.NumberDrag.distance), 0, 0, 0);
    for (uint i = 0; i < 4; i++) ideManualTyped[i] = Wanted.Text.chars[i];
}
