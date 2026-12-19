module engine.songs;
use engine.sound;

// The player's StepMania songs (user://packs, a folder a pack, then a folder a song). A system that runs once asks with
// listSongs or openChart; the host reads the files off the frame (HostCore/SpineSongs.cs), and the rows are there for the
// one frame Songs says they arrived, to spawn entities from:
//
//     if (songs.chartArrived != 0u) SpawnNotes();
//     [Threads(noteRows.count)] void SpawnNotes(uint i) { cmd.Spawn(Note, NoteTime(…), Lane(noteRows[i].lane)); }

/// What was asked for and whether it is here: listArrived and chartArrived are 1 only in the frame the rows are. `found` is 0
/// when the last chart asked for is gone.
public singleton Songs {
    uint listArrived;
    uint chartArrived;
    uint found;
    /// Beat 0 is heard -offset seconds into the song.
    float offset;
    SongsAsk asked;
    SongsNow last;
}

/// Characters of songText, a code point each.
public struct SongText { uint at; uint count; };

/// A song by pack then title, with its charts' place in chartRows.
public struct SongRow { uint keyLo; uint keyHi; SongText title; SongText artist; SongText pack; uint charts; uint chartCount; };

/// A 4-lane chart of song songRows[song]; `index` opens it.
public struct ChartRow { uint song; uint index; uint difficulty; uint meter; };

public const uint RowsPerBeat = 48u;

/// A note, by row then lane. Any kind but a hold or a roll ends where it starts.
public struct NoteRow { int row; int lane; uint kind; int endRow; };
public const uint NoteTap = 0u, NoteHold = 1u, NoteRoll = 2u, NoteMine = 3u;

/// The chart's timing by row, then kind, a tempo at row 0 first: beats per minute, seconds a delay (before the row's notes)
/// or a stop (after them) lasts, or how many rows a warp passes in no time.
public struct SegmentRow { int row; uint kind; float value; };
public const uint SegmentBpm = 0u, SegmentDelay = 1u, SegmentStop = 2u, SegmentWarp = 3u;

inbox SongRow songRows[256];
inbox ChartRow chartRows[1024];
inbox uint songText[16384];
inbox NoteRow noteRows[4096];
inbox SegmentRow segmentRows[256];

struct SongsAsk { uint list; uint open; uint keyLo; uint keyHi; uint chart; };
struct SongsNow { uint listed; uint opened; uint found; float offset; };
inbox SongsNow songsNow[1];
outbox SongsAsk songsAsk[1];

void BeforeFrame() { HearSongs(); }

void HearSongs(Songs s)
{
    SongsNow now = s.last;
    if (songsNow.count > 0u) now = songsNow[0];
    s.listArrived = now.listed != s.last.listed && now.listed == s.asked.list ? 1u : 0u;
    s.chartArrived = now.opened != s.last.opened && now.opened == s.asked.open ? 1u : 0u;
    s.found = now.found;
    s.offset = now.offset;
    s.last = now;
    songsAsk[0] = s.asked;
}

/// Asks for every song and its charts.
public void listSongs(inout Songs s) { s.asked.list++; }

/// Asks for a chart's notes and timing: `chart` is its ChartRow's index. Once they arrive, playSong(m, song, …) plays it.
public void openChart(inout Songs s, Song song, uint chart)
{
    s.asked.open++;
    s.asked.keyLo = song.keyLo;
    s.asked.keyHi = song.keyHi;
    s.asked.chart = chart;
}
