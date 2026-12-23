module mockups.mockups;
using engine.input;
using ui.ui2d as ui;
using mockups.rail as rail;
using mockups.stage as stage;
using mockups.folio as folio;
using mockups.wide as wide;
using mockups.manual as manual;
using mockups.console as console;
using mockups.running as running;
using mockups.tricoro as tricoro;
using mockups.empress as empress;
using mockups.frosted as frosted;
using mockups.glass as glass;

// Mock-ups of the shader IDE, to choose one from: five directions, then two of them after beatmania IIDX, then two in one. They show the same made-up project and nothing in them works.
//
//     ./run.sh game --stack=mockups/mockups
//
// Keys: 1 Rail, 2 Stage, 3 Folio, 4 Console, 5 Running order, 6 Tricoro (from Folio), 7 Empress (from Stage), 8 Frosted folio (Stage's layout, Folio's page),
// 9 Frosted folio in white, 0 Folio in white, G the same with a large game, M its manual, F finding
// something in it; Left and Right go to the one before and after.

const uint Count = 13;

singleton Shown { uint mockup; uint built = 1000; }

void Frame()
{
    ui.HandleInput();
    if (PickMockup()) {
        ClearMockup();
        ClearGlass();
        switch (Shown.mockup) {
            case 0: rail.Build(); break;
            case 1: stage.Build(); break;
            case 2: folio.Build(); break;
            case 3: console.Build(); break;
            case 4: running.Build(); break;
            case 5: tricoro.Build(); break;
            case 6: empress.Build(); break;
            case 7: case 8: frosted.Build(); break;
            case 9: folio.Build(); break;
            case 10: wide.Build(); break;
            case 11: manual.BuildPage(); break;
            case 12: manual.BuildFind(); break;
        }
    }
    switch (Shown.mockup) {
        case 0: rail.SetColours(); break;
        case 1: stage.SetColours(); break;
        case 2: folio.SetColours(); break;
        case 3: console.SetColours(); break;
        case 4: running.SetColours(); break;
        case 5: tricoro.SetColours(); break;
        case 6: empress.SetColours(); break;
        case 7: frosted.SetColours(); break;
        case 8: frosted.SetWhiteColours(); break;
        case 9: case 10: case 11: case 12: folio.SetWhiteColours(); break;
    }
    ui.Layout();
}

/// Returns whether another mock-up is wanted than the one that is there.
bool PickMockup()
{
    for (uint i = 0; i < 10; i++) if (keyPressed(Key1 + i)) Shown.mockup = i;        // the tenth is 0
    if (keyPressed(KeyA + 6)) Shown.mockup = Shown.mockup == 10 ? 9 : 10;               // G, there and back
    if (keyPressed(KeyA + 12)) Shown.mockup = 11;                                       // M
    if (keyPressed(KeyA + 5)) Shown.mockup = 12;                                        // F
    if (keyPressed(KeyRight)) Shown.mockup = (Shown.mockup + 1) % Count;
    if (keyPressed(KeyLeft)) Shown.mockup = (Shown.mockup + Count - 1) % Count;
    bool changed = Shown.mockup != Shown.built;
    Shown.built = Shown.mockup;
    return changed;
}

void ClearMockup(Entity e, ui.Widget) { cmd.Delete(e); }
void ClearGlass(Entity e, glass.Pass) { cmd.Delete(e); }
