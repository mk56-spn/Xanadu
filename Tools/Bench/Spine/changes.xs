// What it costs to run only over what changed, and to turn something off, next to the ways without either (Docs/xslang/frame-lists.md §7.9).
// Each way has things of its own, so each entry of the results is one way's.
module changes;

uniform uint benchCount = 1000;
uniform float benchShare = 0.01;     // of the things, how many are written, or turned off or on, a frame

struct Body { float4x4 turn; float4 colour; uint n; uint writes; }
component Watched { Body b; }
component Plain { Body b; }
component Compared { Body b; }
component Kept { Body b; }
component Out { float4x4 at; }
[CanSwitch] component Switched { Body b; }
component Tagged { Body b; }
tag Off;
tag CanTurn;

singleton Bench { uint made; uint frame; }

uint scramble(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; return x ^ (x >> 16); }
bool picked(uint n) { return float(scramble(n * 2654435761u + Bench.frame) & 0xFFFFFF) < benchShare * 16777216.0; }

Body body(uint n) { Body b = (Body)0; b.turn[0][0] = 1; b.turn[1][1] = 1; b.turn[2][2] = 1; b.turn[3][3] = 1; b.n = n; return b; }

void Frame()
{
    if (Bench.made < benchCount) { Make(); Made(); }
    DriveWatched(); DrivePlain(); DriveCompared();
    WorkWatched(); WorkPlain(); WorkCompared();
    TurnSwitched(); RunSwitched();
    TurnTagged(); RunTagged();
    Next();
}

[Threads(1000)] void Make(uint i)
{
    uint n = Bench.made + i;
    cmd.Spawn(Watched(body(n)), Out());
    cmd.Spawn(Plain(body(n)), Out());
    cmd.Spawn(Compared(body(n)), Kept(body(n)), Out());
    cmd.Spawn(Switched(body(n)), Out(), CanTurn);
    cmd.Spawn(Tagged(body(n)), Out());
}
void Made() { Bench.made += 1000; }
void Next() { Bench.frame++; }

void DriveWatched(ref Watched w) { if (picked(w.b.n)) w.b.writes++; }
void DrivePlain(ref Plain w) { if (picked(w.b.n)) w.b.writes++; }
void DriveCompared(ref Compared w) { if (picked(w.b.n)) w.b.writes++; }

// A few of what a place costs to work out.
float4x4 worked(Body b)
{
    float4x4 m = b.turn;
    m[3][0] = float(b.writes);
    for (uint k = 0; k < 4; k++) m = mul(m, b.turn);
    return m;
}

void WorkWatched([Changed] in Watched w, ref Out o) { o.at = worked(w.b); }
void WorkPlain(in Plain w, ref Out o) { o.at = worked(w.b); }
void WorkCompared(in Compared w, ref Kept k, ref Out o)
{
    if (all(w.b.turn[0] == k.b.turn[0]) && all(w.b.turn[1] == k.b.turn[1]) && all(w.b.turn[2] == k.b.turn[2]) && all(w.b.turn[3] == k.b.turn[3])
        && all(w.b.colour == k.b.colour) && w.b.n == k.b.n && w.b.writes == k.b.writes) return;
    k.b = w.b;
    o.at = worked(w.b);
}

void TurnSwitched(Entity e, CanTurn) { if (picked(at<Switched>(e)->b.n)) { if (isOff<Switched>(e)) switchOn<Switched>(e); else switchOff<Switched>(e); } }
void RunSwitched(in Switched s, ref Out o) { o.at = worked(s.b); }
void TurnTagged(Entity e, in Tagged s) { if (picked(s.b.n)) { if (has<Off>(e)) cmd.Remove(e, Off); else cmd.Add(e, Off); } }
void RunTagged(in Tagged s, !Off, ref Out o) { o.at = worked(s.b); }
