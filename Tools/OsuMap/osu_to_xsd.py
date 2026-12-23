#!/usr/bin/env python3
"""Turns one difficulty of an osu! beatmap (.osz) into the shader data files ar_infinity/marathon plays.

    python3 Tools/OsuMap/osu_to_xsd.py "<map.osz>" [difficulty, or part of its name] [skin.osk]

Writes Assets/ShaderData/osu/marathon_{objects,curves,info,hits,kiai,breaks}.xsd and copies the song to the player's folder,
~/.local/share/xanadu/ar_infinity/song.mp3. Neither belongs in the repo, as they are somebody's map and music: the
folder's .gitignore keeps it out.

With a skin, its hit sounds are copied beside the song. The map says which of them each note plays and how loud; its own samples
aren't used.

What is worked out here, once: slider paths, as straight pieces that stay within 0.1 pixels, slider times from the timing points,
combos, osu!'s stacking, the beats of kiai time, and the breaks.
"""
import math, os, struct, sys, zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "ShaderData", "osu")
SONG = os.path.expanduser("~/.local/share/xanadu/ar_infinity/song.mp3")
HITSOUNDS = os.path.join(os.path.dirname(SONG), "hitsounds")
# As ar_infinity/marathon numbers them. Every hit plays hitnormal, and may add others.
SOUNDS = ["soft-hitnormal", "normal-hitwhistle", "normal-hitfinish", "normal-hitclap", "soft-hitwhistle", "soft-hitfinish",
          "soft-hitclap", "soft-slidertick"]
MOST_HITS = 32000
MOST_KIAI = 256
MOST_BREAKS, SHORTEST_BREAK = 128, 650         # osu! shows nothing in a shorter one, in ms
SCALE, CORNER = 2.25, (384.0, 108.0)            # playfield units to pixels at 1080p, as in ar_infinity/map
MOST_OBJECTS, MOST_POINTS = 10000, 330000       # its pools
SLIDER, SPINNER = 1 << 31, 1 << 30


def sections(text):
    found, now = {}, None
    for line in text.replace("\r", "").split("\n"):
        line = line.strip()
        if line.startswith("[") and line.endswith("]"):
            now = found.setdefault(line[1:-1], [])
        elif line and now is not None and not line.startswith("//"):
            now.append(line)
    return found


def pairs(lines):
    return {k.strip(): v.strip() for k, v in (l.split(":", 1) for l in lines if ":" in l)}


def bezier(points, steps):
    """`steps` + 1 points along a bezier of any degree."""
    out = []
    for n in range(steps + 1):
        t, q = n / steps, points
        while len(q) > 1:
            q = [(a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t) for a, b in zip(q, q[1:])]
        out.append(q[0])
    return out


def arc(a, b, c):
    """The circle's arc from a through b to c, or None when they are in a line."""
    d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1]))
    if abs(d) < 1e-3:
        return None
    sa, sb, sc = (p[0] ** 2 + p[1] ** 2 for p in (a, b, c))
    x = (sa * (b[1] - c[1]) + sb * (c[1] - a[1]) + sc * (a[1] - b[1])) / d
    y = (sa * (c[0] - b[0]) + sb * (a[0] - c[0]) + sc * (b[0] - a[0])) / d
    r = math.hypot(a[0] - x, a[1] - y)
    start, mid, end = (math.atan2(p[1] - y, p[0] - x) for p in (a, b, c))
    turn = 2 * math.pi
    sweep = (end - start) % turn
    if (mid - start) % turn > sweep:
        sweep -= turn
    return [(x + r * math.cos(start + sweep * n / 512), y + r * math.sin(start + sweep * n / 512)) for n in range(513)]


def path(kind, points, length):
    """The slider's line, exactly `length` long: cut there, or its last piece made longer."""
    line = arc(*points) if kind == "P" and len(points) == 3 else None
    if line is None and kind == "C":
        line, p = [], [points[0]] + points + [points[-1]]
        for i in range(1, len(p) - 2):
            for n in range(65):
                t = n / 64
                line.append(tuple(0.5 * (2 * p[i][k] + (p[i + 1][k] - p[i - 1][k]) * t
                    + (2 * p[i - 1][k] - 5 * p[i][k] + 4 * p[i + 1][k] - p[i + 2][k]) * t * t
                    + (3 * p[i][k] - p[i - 1][k] - 3 * p[i + 1][k] + p[i + 2][k]) * t ** 3) for k in (0, 1)))
    if line is None:                             # beziers, a new one at every doubled point; lines the same way
        line, part = [], []
        for i, p in enumerate(points):
            part.append(p)
            if i == len(points) - 1 or p == points[i + 1] or (kind == "L" and len(part) == 2):
                if len(part) > 1:
                    line += bezier(part, 1 if len(part) == 2 else 256)
                part = [p] if kind == "L" else []
    out, walked = [line[0]], 0.0
    for p in line[1:]:
        step = math.dist(p, out[-1])
        if step < 1e-9:
            continue
        if walked + step >= length:
            t = (length - walked) / step
            out.append((out[-1][0] + (p[0] - out[-1][0]) * t, out[-1][1] + (p[1] - out[-1][1]) * t))
            return out
        walked += step
        out.append(p)
    if len(out) > 1 and walked < length:
        a, b = out[-2], out[-1]
        t = 1 + (length - walked) / math.dist(a, b)
        out[-1] = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
    return out


def simple(line, most):
    """The fewest of the line's points that stay within `most` of it (Douglas-Peucker), so corners stay corners."""
    keep, left = {0, len(line) - 1}, [(0, len(line) - 1)]
    while left:
        a, b = left.pop()
        far, at = 0.0, 0
        (ax, ay), (bx, by) = line[a], line[b]
        dx, dy = bx - ax, by - ay
        whole = max(dx * dx + dy * dy, 1e-12)
        for n in range(a + 1, b):
            x, y = line[n][0] - ax, line[n][1] - ay
            t = max(0.0, min(1.0, (x * dx + y * dy) / whole))
            off = math.hypot(x - dx * t, y - dy * t)
            if off > far:
                far, at = off, n
        if far > most:
            keep.add(at)
            left += [(a, at), (at, b)]
    return [line[n] for n in sorted(keep)]


def stack(objects, threshold, scale):
    """osu!'s stacking since version 6: objects in one place within the threshold step up and to the left."""
    for i in range(len(objects) - 1, 0, -1):
        base = objects[i]
        if base["stack"] != 0 or base["kind"] == SPINNER:
            continue
        n = i
        while n > 0:
            n -= 1
            o = objects[n]
            if o["kind"] == SPINNER:
                continue
            if base["start"] - o["end"] > threshold:
                break
            if objects[i]["kind"] == SLIDER:
                if math.dist(o["tail"], base["head"]) < 3:
                    o["stack"] = base["stack"] + 1
                    base = o
                continue
            if o["kind"] == SLIDER and math.dist(o["tail"], base["head"]) < 3:
                offset = base["stack"] - o["stack"] + 1
                for later in objects[n + 1:i + 1]:
                    if math.dist(o["tail"], later["head"]) < 3:
                        later["stack"] -= offset
                break
            if math.dist(o["head"], base["head"]) < 3:
                o["stack"] = base["stack"] + 1
                base = o
    for o in objects:
        by = -6.4 * scale * o["stack"]
        o["head"] = (o["head"][0] + by, o["head"][1] + by)
        o["line"] = [(p[0] + by, p[1] + by) for p in o["line"]]


def save(name, kind, stride, rows):
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, ".gitignore"), "w") as f:
        f.write("*\n")
    body, word = b"".join(rows), kind.encode()
    with open(os.path.join(OUT, name + ".xsd"), "wb") as f:
        f.write(b"XSD1" + struct.pack("<IIH", stride, len(body) // stride, len(word)) + word + body)


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    osz, wanted = zipfile.ZipFile(sys.argv[1]), (sys.argv[2] if len(sys.argv) > 2 else "").lower()
    maps = {n: sections(osz.read(n).decode("utf-8-sig", "replace")) for n in osz.namelist() if n.lower().endswith(".osu")}
    maps = {n: m for n, m in maps.items() if wanted in pairs(m["Metadata"])["Version"].lower()}
    if not maps:
        sys.exit(f"no difficulty like '{wanted}'")
    m = max(maps.values(), key=lambda x: len(x["HitObjects"]))
    general, meta, hard = pairs(m["General"]), pairs(m["Metadata"]), pairs(m["Difficulty"])
    if general.get("Mode", "0") != "0":
        sys.exit("not an osu!standard map")
    size, rate = float(hard["CircleSize"]), float(hard.get("ApproachRate", hard["OverallDifficulty"]))
    if size != 4:
        print(f"circle size {size:g} is drawn as 4")

    timing = []
    for line in m["TimingPoints"]:
        p = line.split(",")
        timing.append((float(p[0]), float(p[1]), int(p[3]) if len(p) > 3 else 1, int(p[5]) if len(p) > 5 else 100,
                       bool(int(p[7]) & 1) if len(p) > 7 else False))
    timing.sort(key=lambda t: t[0])
    first_beat = next(t[1] for t in timing if t[1] > 0)

    def pace(time):
        beat, speed = first_beat, 1.0
        for at, value, *_ in timing:
            if at > time + 0.5:
                break
            if value > 0:
                beat, speed = value, 1.0
            else:
                speed = min(max(-100 / value, 0.1), 10)
        return beat, speed

    # Kiai time, a piece for each run of the same beat: when it starts and ends, one of its beats, and the time between them.
    kiai, beat = [], (0.0, first_beat)
    last = max(timing[-1][0], *(float(l.split(",")[2]) for l in m["HitObjects"])) + 2000
    for n, (at, value, _, _, on) in enumerate(timing):
        until = timing[n + 1][0] if n + 1 < len(timing) else last
        if value > 0:
            beat = (at, value)
        if not on or until <= at:
            continue
        if kiai and kiai[-1][1] == at and kiai[-1][2:] == beat:
            kiai[-1] = (kiai[-1][0], until, *beat)
        else:
            kiai.append((at, until, *beat))
    if len(kiai) > MOST_KIAI:
        sys.exit(f"{len(kiai)} pieces of kiai time, and there is room for {MOST_KIAI}")

    letterbox = float(general.get("LetterboxInBreaks", "0"))
    breaks = [l.split(",") for l in m.get("Events", [])]
    breaks = sorted((float(p[1]), float(p[2]), letterbox) for p in breaks if p[0] in ("2", "Break"))
    breaks = [b for b in breaks if b[1] - b[0] >= SHORTEST_BREAK]
    if len(breaks) > MOST_BREAKS:
        sys.exit(f"{len(breaks)} breaks, and there is room for {MOST_BREAKS}")

    hits = []

    def hit(time, sound, tick=False):
        """What a hit at `time` plays: the samples and loudness of the timing point there, or up to 5 ms after, as in osu!."""
        point = timing[0]
        for t in timing:
            if t[0] > time + 5:
                break
            point = t
        soft, loud = point[2] != 1, max(point[3], 5) / 100
        if tick:
            if soft:
                hits.append((time / 1000, 7, loud))
            return
        hits.append((time / 1000, 0, loud))
        for bit in (0, 1, 2):
            if sound >> bit + 1 & 1:
                hits.append((time / 1000, (4 if soft else 1) + bit, loud))

    objects, combo, number, forced = [], 0, 0, True
    for line in m["HitObjects"]:
        p = line.split(",")
        x, y, start, bits = float(p[0]), float(p[1]), float(p[2]), int(p[3])
        o = dict(kind=0, head=(x, y), tail=(x, y), start=start, end=start, line=[], slides=1, stack=0)
        if bits & 8:
            o.update(kind=SPINNER, end=float(p[5]), number=0, combo=combo)
            forced = True
            hit(o["end"], int(p[4]))
            objects.append(o)
            continue
        if bits & 2:
            shape = p[5].split("|")
            points = [(x, y)] + [tuple(float(v) for v in q.split(":")) for q in shape[1:]]
            beat, speed = pace(start)
            length = float(p[7])
            line_ = path(shape[0], points, length)
            if len(line_) > 1:
                o.update(kind=SLIDER, line=line_, slides=int(p[6]), tail=line_[-1] if int(p[6]) % 2 else (x, y),
                         end=start + length / (100 * float(hard["SliderMultiplier"]) * speed) * beat * int(p[6]))
                once, edges = (o["end"] - start) / o["slides"], p[8].split("|") if len(p) > 8 and p[8] else []
                for n in range(o["slides"] + 1):
                    hit(start + once * n, int(edges[n]) if n < len(edges) else int(p[4]))
                step = beat / float(hard["SliderTickRate"])
                for n in range(o["slides"]):
                    for k in range(1, int((once - 10) / step) + 1):
                        hit(start + once * n + (k * step if n % 2 == 0 else once - k * step), 0, tick=True)
        if o["kind"] != SLIDER:
            hit(start, int(p[4]))
        if bits & 4 or forced:
            number, combo, forced = 0, combo + 1 + (bits >> 4 & 7), False
        number += 1
        o.update(number=number, combo=combo)
        objects.append(o)
    objects.sort(key=lambda o: o["start"])
    if len(objects) > MOST_OBJECTS:
        sys.exit(f"{len(objects)} objects, and there is room for {MOST_OBJECTS}")

    preempt = 1200 + 120 * (5 - rate) if rate < 5 else 1200 - 150 * (rate - 5)
    stack(objects, int(preempt) * float(general.get("StackLeniency", 0.7)), (1 - 0.7 * (size - 5) / 5) / 2)

    colours = pairs(m.get("Colours", []))
    combos = [[int(v) for v in colours[k].split(",")] for k in sorted(colours) if k.startswith("Combo")] \
        or [[255, 192, 0], [0, 202, 0], [18, 124, 255], [242, 24, 57]]
    border = [int(v) for v in colours.get("SliderBorder", "255,255,255").split(",")]
    if len(combos) > 4:
        print(f"{len(combos)} combo colours, of which 4 are used")
        combos = combos[:4]

    def pixels(p):
        return CORNER[0] + p[0] * SCALE, CORNER[1] + p[1] * SCALE

    rows, curves, most, busy, latest = [], [], 0, 0, 0.0
    for o in objects:
        head, first, pieces = tuple(round(v * 16) / 16 for v in pixels(o["head"])), len(curves), 0
        if o["kind"] == SLIDER:
            points = simple([pixels(p) for p in o["line"]], 0.1)
            points[0], pieces = head, len(points) - 1
            curves += [struct.pack("<ff", *p) for p in points]
            most = max(most, pieces)
        busy += o["start"] < latest
        latest = max(latest, o["end"])
        style = o["kind"] | min(o["slides"], 255) << 18 | min(o["number"], 63) << 12 | pieces << 2 | o["combo"] % len(combos)
        rows.append(struct.pack("<ffffII", *head, o["start"] / 1000, max(o["end"], o["start"]) / 1000, style, first))
    if len(curves) > MOST_POINTS:
        sys.exit(f"{len(curves)} curve points, and there is room for {MOST_POINTS}")

    if most > 1023:
        sys.exit(f"a slider needs {most} pieces, and there is room for 1023")

    info = [(len(objects), objects[-1]["start"] / 1000, max(o["end"] for o in objects) / 1000, 0)]
    info += [tuple(v / 255 for v in (combos + [[0, 0, 0]] * 4)[n]) + (1,) for n in range(4)]
    info += [tuple(v / 255 for v in border) + (1,)]
    save("marathon_objects", "HitObject", 24, rows)
    save("marathon_curves", "float2", 8, curves)
    save("marathon_info", "float4", 16, [struct.pack("<ffff", *i) for i in info])
    hits.sort()
    if len(hits) > MOST_HITS:
        sys.exit(f"{len(hits)} hit sounds, and there is room for {MOST_HITS}")
    save("marathon_hits", "HitSound", 12, [struct.pack("<fIf", *h) for h in hits])
    save("marathon_kiai", "Section", 16, [struct.pack("<ffff", *(v / 1000 for v in k)) for k in kiai])
    save("marathon_breaks", "Break", 12, [struct.pack("<fff", b[0] / 1000, b[1] / 1000, b[2]) for b in breaks])
    if len(sys.argv) > 3:
        skin = zipfile.ZipFile(sys.argv[3])
        os.makedirs(HITSOUNDS, exist_ok=True)
        inside = {n.lower(): n for n in skin.namelist()}
        for name in SOUNDS:
            if name + ".wav" not in inside:
                print(f"the skin has no {name}.wav")
                continue
            with open(os.path.join(HITSOUNDS, name + ".wav"), "wb") as f:
                f.write(skin.read(inside[name + ".wav"]))
    os.makedirs(os.path.dirname(SONG), exist_ok=True)
    song = next(n for n in osz.namelist() if n.lower() == general["AudioFilename"].lower())
    if not os.path.exists(SONG) or os.path.getsize(SONG) != osz.getinfo(song).file_size:    # it may be playing
        with open(SONG, "wb") as f:
            f.write(osz.read(song))

    kinds = [o["kind"] for o in objects]
    print(f"{meta['Artist']} - {meta['Title']} [{meta['Version']}] by {meta['Creator']}")
    print(f"{kinds.count(0)} circles, {kinds.count(SLIDER)} sliders, {kinds.count(SPINNER)} spinners, "
          f"{info[0][2] / 60:.1f} minutes; {sum(o['stack'] != 0 for o in objects)} stacked")
    print(f"{len(hits)} hit sounds")
    print(f"{sum(k[1] - k[0] for k in kiai) / 60000:.1f} minutes of kiai time, in {len(kiai)} pieces, and {len(breaks)} breaks")
    print(f"{len(curves)} curve points, up to {most} pieces a slider; "
          f"{busy} objects start before an earlier one ends")


main()
