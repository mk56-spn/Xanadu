module ar_infinity.ar_infinity;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using engine.actions as actions;

// osu! at an approach rate of minus infinity, on a map made up here: 10,000 circles and sliders, all on the screen from the first frame,
// each until it is tapped. An autoplay taps them in order. How it is drawn is in ar_infinity/draw; ar_infinity/marathon
// plays a real map with its song.
//
// Keys: 1 the skin's opacity, 2 the see-through skin, 3 approach circles that take the whole song or (as in osu!) forever,
// 4 hides approach circles or shows them, 5 the cursor, 0 the next skin, Up and Down the song's speed, R from the start.

actions Looks {
    SolidSkin: Key1; SeeThroughSkin: Key2; NextSkin: Key0; CirclesTakeTheSong: Key3; ApproachCircles: Key4; Cursor: Key5;
    Faster: KeyUp; Slower: KeyDown; FromTheStart: KeyR;
}

[Default(1)] uniform float skinOpacity;
[Default(0.05)] uniform float clearOpacity;
[Default(1)] uniform float songSpeed;
[Default(0)] uniform float preempt;      // seconds an approach circle takes; 0 is the map's length
[Default(-1)] uniform float holdAt;      // a moment of the song to go to and stay at
[Default(-1)] uniform float stopAt;      // a moment to stay at once the song gets there

const float Outro = 1.5;

singleton Player { float speed = 1; bool clear; bool forever; float lastHold = -1; }
outbox uint report[16];

void Start() { map.MakeMap(); }

void Frame()
{
    UpdateClock();
    draw.DrawMap();
    Report();
}

void UpdateClock()
{
    if (actions.pressed(Looks.SolidSkin)) Player.clear = false;
    if (actions.pressed(Looks.SeeThroughSkin)) Player.clear = true;
    if (actions.pressed(Looks.CirclesTakeTheSong)) Player.forever = !Player.forever;
    if (actions.pressed(Looks.ApproachCircles)) draw.Wanted.hideRings = !draw.Wanted.hideRings;
    if (actions.pressed(Looks.Cursor)) draw.Wanted.hideCursor = !draw.Wanted.hideCursor;
    if (actions.pressed(Looks.NextSkin)) draw.Wanted.skin = (draw.Wanted.skin + 1) % map.Skins;
    if (actions.pressed(Looks.Faster)) Player.speed = min(Player.speed * 2, 16);
    if (actions.pressed(Looks.Slower)) Player.speed = max(Player.speed / 2, 0.25);
    float speed = Player.speed * songSpeed;
    draw.Wanted.arInfinity = true;
    draw.Wanted.speed = speed;
    draw.Wanted.opacity = Player.clear ? clearOpacity : skinOpacity;
    draw.Wanted.preempt = Player.forever ? draw.Forever : preempt > 0 ? preempt : map.Map.lastStart;

    float time = draw.Song.time;
    if (holdAt < 0 && draw.Song.playing) {
        float to = time + min(dt, 0.1) * speed;
        if (time <= stopAt) to = min(to, stopAt);
        draw.Wanted.restart = to > map.Map.lastEnd + Outro * max(speed, 1);
        time = to;
    }
    if (holdAt != Player.lastHold) { Player.lastHold = holdAt; if (holdAt >= 0) { time = holdAt; draw.Wanted.seek = true; } }
    if (actions.pressed(Looks.FromTheStart)) { time = 0; draw.Wanted.seek = true; }
    draw.Wanted.time = time;
}

void Report()
{
    report[0] = asuint(draw.Song.time); report[1] = draw.Song.playing ? 1 : 0; report[2] = map.Map.sliders; report[3] = asuint(map.Map.lastEnd);
    report[4] = draw.Cache.waits; report[5] = draw.Lists.most; report[6] = draw.Song.next; report[7] = draw.Song.restarts; report[8] = draw.Song.first;
}
