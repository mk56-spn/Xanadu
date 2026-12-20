module engine.songs;
using engine.sound;

// The player's StepMania songs (user://packs/<pack>/<song>). Request them with listSongs or openChart from a system that
// runs once. The host reads the files in the background (HostCore/SpineSongs.cs). The rows are available only in the frame
// where listArrived or chartArrived is 1, so spawn entities from them then:
//
//     if (songs.chartArrived != 0) SpawnNotes();
//     [Threads(noteRows.count)] void SpawnNotes(uint i) { cmd.Spawn(Note, NoteTime(…), Lane(noteRows[i].lane)); }

/// The current request and its result. listArrived and chartArrived are 1 only in the frame the rows arrive. `found` is 0 if
/// the last requested chart doesn't exist.
public singleton Songs {
    uint listArrived;
    uint chartArrived;
    uint found;
    /// Beat 0 is at -offset seconds in the song.
    float offset;
    SongsRequest request;
    SongsState last;
}

/// A range of songText, one code point per element.
public struct SongText { uint at; uint count; };

/// A song. Rows are sorted by pack, then title. `charts` is the index of its first chart in chartRows.
public struct SongRow { uint keyLo; uint keyHi; SongText title; SongText artist; SongText pack; uint charts; uint chartCount; };

/// A 4-lane chart of songRows[song]. Pass `index` to openChart.
public struct ChartRow { uint song; uint index; uint difficulty; uint meter; };

public const uint RowsPerBeat = 48;

/// A note. Rows are sorted by row, then lane. endRow equals row except for holds and rolls.
public struct NoteRow { int row; int lane; uint kind; int endRow; };
public const uint NoteTap = 0, NoteHold = 1, NoteRoll = 2, NoteMine = 3;

/// A timing change, sorted by row, then kind; the first is the tempo at row 0. `value` is beats per minute, the seconds of a
/// delay (before the row's notes) or a stop (after them), or the number of rows a warp skips.
public struct SegmentRow { int row; uint kind; float value; };
public const uint SegmentBpm = 0, SegmentDelay = 1, SegmentStop = 2, SegmentWarp = 3;

inbox SongRow songRows[256];
inbox ChartRow chartRows[1024];
inbox uint songText[16384];
inbox NoteRow noteRows[4096];
inbox SegmentRow segmentRows[256];

struct SongsRequest { uint list; uint open; uint keyLo; uint keyHi; uint chart; };
struct SongsState { uint listed; uint opened; uint found; float offset; };
inbox SongsState songsState[1];
outbox SongsRequest songsRequest[1];

void BeforeFrame() { ReadSongs(); }

void ReadSongs(Songs s)
{
    SongsState state = s.last;
    if (songsState.count > 0) state = songsState[0];
    s.listArrived = state.listed != s.last.listed && state.listed == s.request.list ? 1 : 0;
    s.chartArrived = state.opened != s.last.opened && state.opened == s.request.open ? 1 : 0;
    s.found = state.found;
    s.offset = state.offset;
    s.last = state;
    songsRequest[0] = s.request;
}

/// Requests all songs and their charts.
public void listSongs(inout Songs s) { s.request.list++; }

/// Requests a chart's notes and timing. `chart` is ChartRow.index. Once they arrive, playSong(m, song, …) plays the song.
public void openChart(inout Songs s, Song song, uint chart)
{
    s.request.open++;
    s.request.keyLo = song.keyLo;
    s.request.keyHi = song.keyHi;
    s.request.chart = chart;
}
