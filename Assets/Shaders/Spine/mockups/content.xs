module mockups.content;
using engine.text;
using ui.icons as icons;

// What every mock-up shows: a made-up game project, opened at one frame of it.

/// The project's files. The first FileCount are its own; `streams.xs` is open and has been changed.
public const uint FileCount = 11, OpenFile = 9, MainFile = 5;
public Characters fileName(uint i)
{
    switch (i) {
        case 0: return "arms.xs";
        case 1: return "camera.xs";
        case 2: return "components.xs";
        case 3: return "dash.xs";
        case 4: return "events.xs";
        case 5: return "frame.xs";
        case 6: return "hud.xs";
        case 7: return "prefabs.xs";
        case 8: return "route.xs";
        case 9: return "streams.xs";
    }
    return "world.xs";
}
public uint fileLines(uint i) { static const uint lines[11] = { 148, 62, 94, 117, 31, 40, 86, 73, 129, 51, 164 }; return lines[i]; }

public const uint PackageCount = 3;
public Characters packageName(uint i)
{
    switch (i) {
        case 0: return "engine";
        case 1: return "render";
    }
    return "ui";
}

/// The calls of Frame(), in the order they run. HoldStreams is selected.
public const uint CallCount = 11, SelectedCall = 3, FirstUpdate = 1, FirstDraw = 8;
public Characters callName(uint i)
{
    switch (i) {
        case 0: return "ReadInput";
        case 1: return "FollowRoute";
        case 2: return "StartStreams";
        case 3: return "HoldStreams";
        case 4: return "MoveNotes";
        case 5: return "JudgeNotes";
        case 6: return "MoveCharacter";
        case 7: return "MoveCamera";
        case 8: return "DrawWorld";
        case 9: return "DrawStreams";
    }
    return "DrawHud";
}
public Characters callFile(uint i)
{
    switch (i) {
        case 0: return "engine.input";
        case 1: return "route.xs";
        case 2: case 3: case 4: case 5: return "streams.xs";
        case 6: return "dash.xs";
        case 7: return "camera.xs";
        case 8: return "world.xs";
        case 9: return "streams.xs";
    }
    return "hud.xs";
}
/// Hundredths of a millisecond on the GPU. They add up to FrameCost.
public uint callCost(uint i) { static const uint cost[11] = { 2, 6, 3, 9, 11, 5, 4, 1, 74, 31, 12 }; return cost[i]; }
public const uint FrameCost = 158, FrameBudget = 417;

/// The world's entities by prefab.
public const uint KindCount = 7;
public Characters kindName(uint i)
{
    switch (i) {
        case 0: return "Note";
        case 1: return "Block";
        case 2: return "StreamPath";
        case 3: return "Arm";
        case 4: return "Light";
        case 5: return "Character";
    }
    return "Route";
}
public Characters kindTotal(uint i)
{
    switch (i) {
        case 0: return "1,152";
        case 1: return "118";
        case 2: return "6";
        case 3: case 4: return "3";
    }
    return "1";
}

/// The selected entity's fields: StreamPath #32771.
public const uint FieldCount = 6;
public Characters fieldName(uint i)
{
    switch (i) {
        case 0: return "beat";
        case 1: return "length";
        case 2: return "arm";
        case 3: return "head";
        case 4: return "stretch";
    }
    return "order";
}
public Characters fieldValue(uint i)
{
    switch (i) {
        case 0: return "12.00";
        case 1: return "8.00";
        case 2: return "2";
        case 3: return "412.0, –86.5";
        case 4: return "0.18";
    }
    return "4";
}

public const uint TrackCount = 6;
public Characters trackName(uint i)
{
    switch (i) {
        case 0: return "Input";
        case 1: return "Music";
        case 2: return "Beats";
        case 3: return "Streams";
        case 4: return "Spawned";
    }
    return "Frame time";
}

/// Writes hundredths of a millisecond as "0.74".
public Text costText(uint hundredths, float size, uint align, uint face = Sans)
{
    Text t = makeText("", size, align, face);
    textAddFixed(t, float(hundredths) / 100, 2);
    return t;
}
public Text numberText(uint number, float size, uint align, uint face = Sans)
{
    Text t = makeText("", size, align, face);
    textAdd(t, number);
    return t;
}
