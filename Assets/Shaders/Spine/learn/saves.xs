module learn.saves;
using engine.input;
using engine.place as place;
using engine.scene as scene;
using engine.text as text;

// engine.scene's saved games. Click to put down a coin, hold the right button to rub them out. 1, 2 and 3 save the coins to a slot;
// Shift with the number loads it, Delete with it empties it. What is saved is every entity with a SceneId: its [Saved] components.
// The turning ring has none, so a load leaves it alone.

const uint Coins = 1;                       // the scene the coins are in
const uint Version = 2;                     // of the saves: 1 had no colours, so an old one's are given when it comes

[Saved] component Coin { float2 at; float size; }
[Saved] component Tint { float3 colour = float3(0, 0, 0); }
component SlotLine { uint slot; }
tag Status;
tag Ring;

prefab Piece { scene.SceneId; Coin; Tint; DrawRect; DrawOrder(2); }
prefab Screen { FillsTarget; DrawOrder(0); }
prefab Turning { Ring; DrawRect(float4(860, 440, 200, 200)); DrawOrder(1); }
prefab Line : text.TextLine { DrawOrder(3); }
singleton Background : Screen { }
singleton Said { uint coins; uint what; uint slot; }

const uint SaidSaved = 1, SaidLoaded = 2, SaidFailed = 3;

void Start() { SpawnScreen(); FirstCoins(); }

void SpawnScreen()
{
    cmd.Spawn(Turning);
    cmd.Spawn(Line, Status, DrawRect(float4(40, 24, 1840, 40)));
    for (uint i = 0; i < 3; i++) cmd.Spawn(Line, SlotLine(i + 1), DrawRect(float4(40, 80 + 44 * i, 900, 36)));
}

[Threads(60)] void FirstCoins(uint i)
{
    float a = i * 2.399963, far = 40 * sqrt(float(i) + 0.5);
    cmd.Spawn(Piece, scene.SceneId(Coins), Coin(float2(960, 600) + far * float2(cos(a), sin(a)), 14 + 8 * frac(i * 0.618)), Tint(tintOf(i)));
}

float3 tintOf(uint i) { return 0.6 + 0.4 * cos(float3(0, 2.1, 4.2) + i * 0.7); }

void Frame()
{
    if ((Pointer.pressed & 1) != 0) PutDown();
    if ((Pointer.held & 2) != 0) RubOut();
    if (keyPressed(Key1) || keyPressed(Key2) || keyPressed(Key3)) UseSlot();
    HearLoaded();
    HearSaved();
    HearFailed();
    ColourOld();
    Recount();
    CountCoins();
    PlaceCoins();
    WriteStatus();
    WriteSlots();
    text.Layout();
}

void PutDown() { cmd.Spawn(Piece, scene.SceneId(Coins), Coin(Pointer.position, 20), Tint(tintOf(Said.coins))); }
void RubOut(Entity e, in Coin c) { if (distance(c.at, Pointer.position) < c.size + 20) cmd.Delete(e); }

void UseSlot()
{
    uint slot = keyPressed(Key1) ? 1 : keyPressed(Key2) ? 2 : 3;
    if (keyHeld(KeyDelete)) scene.deleteGame(slot);
    else if (keyHeld(KeyLeftShift)) { scene.unload(Coins); scene.loadGame(slot, Coins); }
    else scene.saveGame(slot, Coins, Version);
}

void HearLoaded(scene.Loaded l) { Said.what = SaidLoaded; Said.slot = scene.slotOf(l.file); }
void HearSaved(scene.Saved s) { Said.what = SaidSaved; Said.slot = scene.slotOf(s.file); }
void HearFailed(scene.Failed f) { Said.what = SaidFailed; Said.slot = scene.slotOf(f.file); }
/// A save from before coins had colours has none in it, so they are black: given one here.
void ColourOld(Entity e, ref Tint t) { if (all(t.colour == 0)) t.colour = tintOf(e.id); }

void Recount() { Said.coins = 0; }
void CountCoins(Coin) { Said.coins += 1; }
void PlaceCoins(ref DrawRect r, in Coin c) { r = DrawRect(float4(c.at - c.size, c.size * 2, c.size * 2)); }

void WriteStatus(ref text.Text t, Status)
{
    text.textClear(t);
    text.textAdd(t, "COINS ");
    text.textAdd(t, Said.coins);
    if (Said.what != 0) {
        if (Said.what == SaidSaved) text.textAdd(t, "   SAVED TO ");
        else if (Said.what == SaidLoaded) text.textAdd(t, "   LOADED ");
        else text.textAdd(t, "   COULDN'T USE ");
        text.textAdd(t, Said.slot);
    }
}

void WriteSlots(ref text.Text t, in SlotLine l)
{
    scene.Slot slot = scene.Slots.all[l.slot];
    text.textClear(t);
    text.textAdd(t, "SLOT ");
    text.textAdd(t, l.slot);
    if (slot.state == scene.SlotState.Empty) text.textAdd(t, "  EMPTY");
    else if (slot.state == scene.SlotState.Broken) text.textAdd(t, "  CAN'T BE READ");
    else {
        text.textAdd(t, "  SAVED, MINUTES AGO: ");
        text.textAdd(t, slot.minutesOld);
    }
}

colour BackgroundLook(Background, Pixel px) { return float4(0.05, 0.055, 0.075, 1); }

colour CoinLook(in Coin c, in Tint t, Pixel px)
{
    float far = length(px.local);
    float3 lit = t.colour * (far > c.size * 0.72 ? 0.7 : 1);
    return float4(lit, saturate(c.size - far));
}

colour RingLook(Ring, Pixel px)
{
    float a = atan2(px.local.y, px.local.x) + time;
    return float4(0.35, 0.4, 0.5, 1) * saturate(2 - abs(length(px.local) - 90)) * step(0, sin(a * 6));
}
