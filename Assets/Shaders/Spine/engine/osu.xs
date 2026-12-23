module engine.osu;
using engine.sound;

// The player's osu! maps: the .osz files in user://beatmaps, as osu! shares them. Request them with listMaps or openMap. The host reads
// the files in the background (HostCore/SpineOsu.cs). A list's rows are there only in the frame where listArrived is 1; a map fills the
// pools below, and its `osuInfo` and `osuColours` are there in the frame where mapArrived is 1:
//
//     void Start() { osu.listMaps(); }
//     void Frame() { if (osu.Maps.listArrived != 0) OpenFirst(); if (osu.Maps.mapArrived != 0) TakeMap(); … }
//
// Places are in units of osu!'s playfield, 512x384, and times in seconds.

/// The current request and its result. listArrived and mapArrived are 1 only in the frame the rows arrive. `found` is 0 if the last
/// requested map is gone or can't be read.
public singleton Maps {
    uint listArrived;
    uint mapArrived;
    uint found;
    MapsRequest request;
    MapsState last;
}

/// A range of osuText, one code point per element.
public struct MapText { uint at; uint count; };

/// A difficulty of a map. The newest file's come first, its biggest first. `seconds` is when its last object starts.
public struct MapRow { uint keyLo; uint keyHi; MapText title; MapText artist; MapText version; MapText creator; uint objects; float seconds; };

/// The opened map: how many rows of each pool it fills (they can be fewer than it has), a circle's radius, and 1 when it wants osu!'s
/// letterbox in its breaks.
public struct MapInfo { uint objects; uint curves; uint hits; uint combo; uint kiai; uint breaks; uint colours; float radius; float letterbox; float circleSize; float approachRate; };

public const uint Circle = 0, Slider = 1, Spinner = 2;
/// A hit object, moved by osu!'s stacking, in order of `start`. `combo` counts the map's combos, for their colours; `number` is the one it
/// shows; `slides` is how often a slider's ball goes along it. Its curve is `pieces` + 1 points from `curve` on, up to 1023 pieces.
public struct MapObject { float2 head; float start; float end; uint kind; uint combo; uint number; uint slides; uint curve; uint pieces; };
/// What a hit sounds like: the map's own sample, and the player's skin's. Each is a sound, or NoSound. In order of time.
public struct MapHit { float time; uint own; uint skin; float volume; };
/// A part of kiai time, with one of its beats and the seconds from one to the next.
public struct MapKiai { float start; float end; float firstBeat; float beat; };
public struct MapBreak { float start; float end; };

public const uint MostMaps = 256;
public const uint NoSound = 0xFFFFFFFF;

public inbox MapRow osuMaps[256];
public inbox uint osuText[65536];
public inbox MapInfo osuInfo[1];
public inbox float4 osuColours[9];                     // a slider's border, then the combos'

public pool Buffer osuObjects { type: MapObject, rows: 16384 };
public pool Buffer osuCurves { type: float2, rows: 524288 };
public pool Buffer osuHits { type: MapHit, rows: 65536 };
public pool Buffer osuCombo { type: float, rows: 65536 };      // when the combo goes up, in order
public pool Buffer osuKiai { type: MapKiai, rows: 1024 };
public pool Buffer osuBreaks { type: MapBreak, rows: 256 };

struct MapsRequest { uint list; uint open; uint keyLo; uint keyHi; };
struct MapsState { uint listed; uint opened; uint found; };
inbox MapsState osuState[1];
outbox MapsRequest osuRequest[1];

void BeforeFrame()
{
    MapsState state = Maps.last;
    if (osuState.count > 0) state = osuState[0];
    Maps.listArrived = state.listed != Maps.last.listed && state.listed == Maps.request.list ? 1 : 0;
    Maps.mapArrived = state.opened != Maps.last.opened && state.opened == Maps.request.open ? 1 : 0;
    Maps.found = state.found;
    Maps.last = state;
    osuRequest[0] = Maps.request;
}

/// Requests the list of maps.
public void listMaps() { Maps.request.list++; }

/// Requests a map. Once it arrives, playSong(map, …) plays its song and playMapSound its sounds.
public void openMap(Song map)
{
    Maps.request.open++;
    Maps.request.keyLo = map.keyLo;
    Maps.request.keyHi = map.keyHi;
}

/// Plays a sound of the opened map: MapHit.own or MapHit.skin.
public void playMapSound(uint sound, float volume) { if (sound != NoSound) playSound(LoadedSounds + sound, volume); }
