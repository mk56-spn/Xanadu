module ar_infinity.map_settings;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using ar_infinity.osu_map as taken;
using ar_infinity.combo as combo;
using ui.setting_rows as rows;
using ui.ui2d as ui;
using engine.input as input;

// How a map is shown: osu! mods (HR, HD, HT, DT, NC, AR Infinity), the skin and its opacity, the combo, approach circles and autoplay's cursor, with their keys.

/// What the sliders start at. A new value from outside moves them.
[Default(1)] uniform float skinOpacity;
[Default(0)] uniform float preempt;      // seconds an approach circle takes in AR Infinity; 0 is the map's length
[Default(0.05)] uniform float clearOpacity;      // what key 2 sets

const float ShortestApproach = 1;
/// The song's length as far as approach circles go.
float songLength() { return max(map.Map.lastStart, 2 * ShortestApproach); }

/// osu!'s mods for the song's speed. One is on at a time: Half Time and Double Time keep the song's pitch, Nightcore raises it.
public const uint NoSpeedMod = 0, HalfTime = 1, DoubleTime = 2, Nightcore = 3;
public singleton SpeedMod { uint on; }
public float modSpeed() { return SpeedMod.on == NoSpeedMod ? 1 : SpeedMod.on == HalfTime ? 0.75 : 1.5; }
void toggleSpeedMod(uint mod) { SpeedMod.on = SpeedMod.on == mod ? NoSpeedMod : mod; }

singleton Rows { Entity hr; Entity hd; Entity halfTime; Entity doubleTime; Entity nightcore; Entity arInf; Entity aero; Entity argon; Entity rafis; Entity plain; Entity cookiezi; Entity whitecat; Entity cyber; Entity apex; Entity frost; Entity winter; Entity bgDim; Entity combo; Entity opacity; Entity rings; Entity forever; Entity approach; Entity cursor; float lastOpacity = -1; float lastPreempt = -1; float lastSong = -1; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Map", rows.IconCircle);
    Rows.hr = rows.addSwitch(group, "Hard Rock (HR)  (J)", false);
    Rows.hd = rows.addSwitch(group, "Hidden (HD)  (H)", false);
    Entity speeds = rows.addChoices(group);
    Entity halfTime = rows.addChoice(speeds, "HT 0.75x  (T)"), doubleTime = rows.addChoice(speeds, "DT 1.5x  (D)"), nightcore = rows.addChoice(speeds, "NC 1.5x  (N)");
    Rows.halfTime = halfTime;
    Rows.doubleTime = doubleTime;
    Rows.nightcore = nightcore;
    Rows.arInf = rows.addSwitch(group, "AR Infinity  (I)", false);
    Entity skins = rows.addChoices(group);
    Entity aero = rows.addChoice(skins, "Aero"), argon = rows.addChoice(skins, "Argon"), rafis = rows.addChoice(skins, "Rafis"), plain = rows.addChoice(skins, "Plain");
    Entity moreSkins = rows.addChoices(group);
    Entity cookiezi = rows.addChoice(moreSkins, "Cookiezi"), whitecat = rows.addChoice(moreSkins, "WhiteCat"), cyber = rows.addChoice(moreSkins, "Cyber"), apex = rows.addChoice(moreSkins, "Apex");
    Entity frostRow = rows.addChoices(group);
    Entity frost = rows.addChoice(frostRow, "Frost (Kawase)"), winter = rows.addChoice(frostRow, "Winter (Snowscape)");
    Rows.aero = aero;
    Rows.argon = argon;
    Rows.rafis = rafis;
    Rows.plain = plain;
    Rows.cookiezi = cookiezi;
    Rows.whitecat = whitecat;
    Rows.cyber = cyber;
    Rows.apex = apex;
    Rows.frost = frost;
    Rows.winter = winter;
    Rows.bgDim = rows.addSlider(group, "Background dim", rows.Percent, draw.Wanted.bgDim, 0, 1);
    Rows.opacity = rows.addSlider(group, "Skin opacity  (1, 2)", rows.Percent, skinOpacity, 0.02, 1);
    Rows.rings = rows.addSwitch(group, "Approach circles  (4)", true);
    Rows.forever = rows.addSwitch(group, "AR∞ never close in  (3)", false);
    Rows.approach = rows.addSlider(group, "AR∞ circles take", rows.PowerOfTwo, log2(songLength()), log2(ShortestApproach), log2(songLength()));
    Rows.combo = rows.addSwitch(group, "Combo & HUD  (C)", combo.Combo.on);
    Rows.cursor = rows.addSwitch(group, "Cursor  (5)", true);
}

/// Opacity and approach time change when their slider is let go, as the pile or the lists are then made again.
public void Apply()
{
    draw.Wanted.opacity = Rows.lastOpacity < 0 ? skinOpacity : draw.Wanted.opacity;
    if (!rows.isMade(Rows.cursor)) return;
    if (skinOpacity != Rows.lastOpacity) { Rows.lastOpacity = skinOpacity; rows.setValue(Rows.opacity, skinOpacity); }
    bool another = songLength() != Rows.lastSong;
    if (another) { Rows.lastSong = songLength(); rows.setMaximum(Rows.approach, log2(songLength())); }
    if (another || preempt != Rows.lastPreempt) { Rows.lastPreempt = preempt; rows.setValue(Rows.approach, log2(preempt > 0 ? preempt : songLength())); }
    if (input.keyPressed(input.Key1)) rows.setValue(Rows.opacity, 1);
    if (input.keyPressed(input.Key1 + 1)) rows.setValue(Rows.opacity, clearOpacity);
    if (input.keyPressed(input.Key1 + 2)) rows.turn(Rows.forever);
    if (input.keyPressed(input.Key1 + 3)) rows.turn(Rows.rings);
    if (input.keyPressed(input.Key1 + 4)) rows.turn(Rows.cursor);
    if (input.keyPressed(input.KeyC)) rows.turn(Rows.combo);
    if (input.keyPressed(input.KeyA + 9)) rows.turn(Rows.hr);
    if (input.keyPressed(input.KeyA + 7)) rows.turn(Rows.hd);
    if (input.keyPressed(input.KeyA + 8)) rows.turn(Rows.arInf);

    Entity clicked = ui.PointerState.clicked;
    if (input.keyPressed(input.KeyT) || clicked == Rows.halfTime) toggleSpeedMod(HalfTime);
    if (input.keyPressed(input.KeyD) || clicked == Rows.doubleTime) toggleSpeedMod(DoubleTime);
    if (input.keyPressed(input.KeyN) || clicked == Rows.nightcore) toggleSpeedMod(Nightcore);
    rows.pick(Rows.halfTime, SpeedMod.on == HalfTime);
    rows.pick(Rows.doubleTime, SpeedMod.on == DoubleTime);
    rows.pick(Rows.nightcore, SpeedMod.on == Nightcore);
    if (input.keyPressed(input.Key1 + 9)) draw.Wanted.skin = (draw.Wanted.skin + map.Skins - 1) % map.Skins;
    if (clicked == Rows.aero) draw.Wanted.skin = map.Aero;
    if (clicked == Rows.argon) draw.Wanted.skin = map.Argon;
    if (clicked == Rows.rafis) draw.Wanted.skin = map.Rafis;
    if (clicked == Rows.plain) draw.Wanted.skin = map.Plain;
    if (clicked == Rows.cookiezi) draw.Wanted.skin = map.Cookiezi;
    if (clicked == Rows.whitecat) draw.Wanted.skin = map.WhiteCat;
    if (clicked == Rows.cyber) draw.Wanted.skin = map.Cyber;
    if (clicked == Rows.apex) draw.Wanted.skin = map.Apex;
    if (clicked == Rows.frost) draw.Wanted.skin = map.Frost;
    if (clicked == Rows.winter) draw.Wanted.skin = map.Winter;
    rows.pick(Rows.aero, draw.Wanted.skin == map.Aero);
    rows.pick(Rows.argon, draw.Wanted.skin == map.Argon);
    rows.pick(Rows.rafis, draw.Wanted.skin == map.Rafis);
    rows.pick(Rows.plain, draw.Wanted.skin == map.Plain);
    rows.pick(Rows.cookiezi, draw.Wanted.skin == map.Cookiezi);
    rows.pick(Rows.whitecat, draw.Wanted.skin == map.WhiteCat);
    rows.pick(Rows.cyber, draw.Wanted.skin == map.Cyber);
    rows.pick(Rows.apex, draw.Wanted.skin == map.Apex);
    rows.pick(Rows.frost, draw.Wanted.skin == map.Frost);
    rows.pick(Rows.winter, draw.Wanted.skin == map.Winter);

    draw.Wanted.hr = rows.isOn(Rows.hr);
    draw.Wanted.hd = rows.isOn(Rows.hd);
    draw.Wanted.arInfinity = rows.isOn(Rows.arInf);

    // Hide settings that don't apply in the current mode so the popup stays clean and uncluttered.
    bool showRings = !draw.Wanted.hd;
    bool showArInf = draw.Wanted.arInfinity && showRings && rows.isOn(Rows.rings);
    rows.setRowShown(Rows.rings, showRings);
    rows.setRowShown(Rows.forever, showArInf);
    rows.setRowShown(Rows.approach, showArInf && !rows.isOn(Rows.forever));

    combo.Combo.on = rows.isOn(Rows.combo);
    draw.Wanted.hideRings = !rows.isOn(Rows.rings);
    draw.Wanted.hideCursor = !rows.isOn(Rows.cursor);
    if (!rows.isHeld(Rows.bgDim) || !draw.Wanted.arInfinity) draw.Wanted.bgDim = rows.valueOf(Rows.bgDim);
    if (!rows.isHeld(Rows.opacity)) draw.Wanted.opacity = rows.valueOf(Rows.opacity);
    if (!rows.isHeld(Rows.approach) && draw.Wanted.arInfinity) draw.Wanted.preempt = rows.isOn(Rows.forever) ? draw.Forever : min(exp2(rows.valueOf(Rows.approach)), songLength());
}
