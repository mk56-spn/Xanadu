module engine.songs;
using engine.sound;

// The player's StepMania songs (user://packs/<pack>/<song>). Request them with listSongs or openChart. The host reads the
// files in the background (HostCore/SpineSongs.cs). The rows are available only in the frame where listArrived or chartArrived
// is 1, so spawn entities from them then:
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

void BeforeFrame()
{
    SongsState state = Songs.last;
    if (songsState.count > 0) state = songsState[0];
    Songs.listArrived = state.listed != Songs.last.listed && state.listed == Songs.request.list ? 1 : 0;
    Songs.chartArrived = state.opened != Songs.last.opened && state.opened == Songs.request.open ? 1 : 0;
    Songs.found = state.found;
    Songs.offset = state.offset;
    Songs.last = state;
    songsRequest[0] = Songs.request;
}

/// Requests all songs and their charts.
public void listSongs() { Songs.request.list++; }

/// Requests a chart's notes and timing. `chart` is ChartRow.index. Once they arrive, playSong(song, …) plays the song.
public void openChart(Song song, uint chart)
{
    Songs.request.open++;
    Songs.request.keyLo = song.keyLo;
    Songs.request.keyHi = song.keyHi;
    Songs.request.chart = chart;
}

/// The song time of a row of the open chart. `offset` is Songs.offset. A delay on the row itself comes before its notes; a stop comes after them.
public float rowToSeconds(int row, float offset)
{
    float t = -offset, secondsPerRow = 0;
    int at = 0, warpEnd = 0;
    for (uint i = 0; i < segmentRows.count; i++) {
        SegmentRow s = segmentRows[i];
        if (s.row > row) break;
        t += float(max(0, s.row - max(at, warpEnd))) * secondsPerRow;
        at = s.row;
        if (s.kind == SegmentBpm) secondsPerRow = 60 / (s.value * float(RowsPerBeat));
        else if (s.kind == SegmentDelay || (s.kind == SegmentStop && s.row < row)) t += s.value;
        else if (s.kind == SegmentWarp) warpEnd = max(warpEnd, s.row + int(s.value));
    }
    return t + float(max(0, row - max(at, warpEnd))) * secondsPerRow;
}

/// The beat of the open chart that is at a song time, the other way round: during a stop or a delay it stands still.
public float beatAt(float seconds, float offset)
{
    float t = -offset, secondsPerRow = 0;
    int at = 0, warpEnd = 0;
    for (uint i = 0; i < segmentRows.count; i++) {
        SegmentRow s = segmentRows[i];
        float next = t + float(max(0, s.row - max(at, warpEnd))) * secondsPerRow;
        if (secondsPerRow > 0 && next > seconds) break;
        t = next;
        at = s.row;
        if (s.kind == SegmentBpm) secondsPerRow = 60 / (s.value * float(RowsPerBeat));
        else if (s.kind == SegmentWarp) warpEnd = max(warpEnd, s.row + int(s.value));
        else {
            if (seconds < t + s.value) return float(at) / float(RowsPerBeat);
            t += s.value;
        }
    }
    if (secondsPerRow <= 0) return 0;
    return (float(max(at, warpEnd)) + (seconds - t) / secondsPerRow) / float(RowsPerBeat);
}
