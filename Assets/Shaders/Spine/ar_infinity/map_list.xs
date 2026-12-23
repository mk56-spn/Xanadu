module ar_infinity.map_list;
using ar_infinity.osu_map as taken;
using engine.osu as osu;
using engine.sound;
using engine.text as text;
using ui.setting_rows as rows;
using ui.theme;
using ui.ui2d as ui;

// The player's osu! maps, as a list to pick from: every difficulty of each .osz file in user://beatmaps, the newest file's first. The
// first of them opens by itself. A world calls build in its Start and Apply each frame, and takes the map in when it arrives.

const uint TitleWidth = 34;              // characters

/// What a row of the list opens.
component Opens { uint keyLo; uint keyHi; }
prefab Name : ui.Label { ui.Grow(1); ui.Box(float2(0, 24)); }
prefab Count : ui.Label { ui.Box(float2(0, 24)); ui.Style(ThemeNone, ThemeTextDim, 0); }

/// The map that plays, or is being opened.
singleton Chosen { Song map; }
singleton List { Entity group; Entity note; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Maps", rows.IconList);
    Entity note = cmd.SpawnChild(group, Name, text.makeText("Looking for maps", 14));
    List.group = group;
    List.note = note;
    osu.listMaps();
}

void choose(Song map)
{
    Chosen.map = map;
    osu.openMap(map);
}

public void Apply()
{
    FillList();
    PickRow();
    MarkRow();
    TellNote();
}

void addMapText(inout text.Text t, osu.MapText s, uint most)
{
    for (uint i = 0; i < min(s.count, most); i++) text.textAddChar(t, osu.osuText[s.at + i]);
    if (s.count > most) text.textAddChar(t, 0x2026);
}

void FillList()
{
    if (osu.Maps.listArrived == 0) return;
    for (uint i = 0; i < osu.osuMaps.count; i++) {
        osu.MapRow row = osu.osuMaps[i];
        Entity e = cmd.SpawnChild(List.group, rows.Choice, Opens(row.keyLo, row.keyHi));
        // The difficulty, and its map in what is left of the line.
        text.Text name = text.makeText("", 14), count = text.makeText("", 14);
        addMapText(name, row.version, 20);
        text.textAdd(name, " – ");
        addMapText(name, row.title, TitleWidth - min(row.version.count, 20));
        text.textAdd(count, row.objects);
        cmd.SpawnChild(e, Name, name);
        cmd.SpawnChild(e, Count, count);
    }
    if (osu.osuMaps.count > 0) { Song first = { osu.osuMaps[0].keyLo, osu.osuMaps[0].keyHi }; choose(first); }
}

void PickRow()
{
    Entity e = ui.PointerState.clicked;
    if (!has<Opens>(e)) return;
    Opens o = get<Opens>(e);
    if (o.keyLo == Chosen.map.keyLo && o.keyHi == Chosen.map.keyHi) return;
    Song map = { o.keyLo, o.keyHi };
    choose(map);
}

void MarkRow(in Opens o, ref rows.Picked picked) { picked.on = o.keyLo == Chosen.map.keyLo && o.keyHi == Chosen.map.keyHi; }

void TellNote()
{
    if (!has<text.Text>(List.note)) return;
    if (osu.Maps.listArrived != 0 && osu.osuMaps.count == 0) text.setText(List.note, "Put .osz files in user://beatmaps");
    if (osu.Maps.listArrived != 0 && osu.osuMaps.count > 0) text.setText(List.note, "Opening the map");
    if (osu.Maps.mapArrived == 0) return;
    if (osu.Maps.found == 0) Chosen.map = taken.Taken.song;      // the one before plays on
    if (osu.Maps.found == 0) text.setText(List.note, "That map can't be read");
    else if (taken.Taken.refused > 0) text.setText(List.note, "That map is too big");
    else text.setText(List.note, "Difficulty, and how many objects it has");
}
