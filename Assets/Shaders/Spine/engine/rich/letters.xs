module engine.rich.letters;
using engine.rich.glyphs;
using engine.rich.dispatch;

// Letter effects a reaction drives: `each letter in hot: lift(6) : spring(0.2), stagger(0.03);`
// (Docs/xslang/reactive-ui.md §7). A drive is one value for the whole text with the last 1.28 s of it kept, and a letter
// reads it as it was `stagger` seconds ago for each letter before it in its span. Turning back mid-way so ripples along.

const uint HistoryRows = 128;
const float HistoryStep = 0.01;

/// One effect's amount over time. A stagger past 1.28 s in all reads the oldest value kept.
public struct LetterDrive {
    uint span;          // the hash of the tag it is for, 0 for every letter
    uint effect;        // the hash of its effect's name, 0 for none
    uint args[6];
    float stagger;      // seconds a letter
    float base;         // where it rests: 0, or 1 once an `on` has set it
    float value;
    float speed;
    float lastTime;     // when the newest value kept was so
    uint cursor;        // where that one is
    uint history[64];   // 128 halves, one each 1/100 s
};

public component Letters { LetterDrive drives[2]; }

/// What a drive drives. Another effect starts from its own defaults.
public void letterEffect(LetterDrive* d, uint effect, uint span, float stagger)
{
    d->span = span;
    d->stagger = stagger;
    if (d->effect == effect) return;
    uint args[6];
    _richEffectDefaults(effect, args);
    d->effect = effect;
    d->args = args;
}

void putArgument(LetterDrive* d, uint slot, uint kind, float v) { if (slot < 6u) d->args[slot] = kind == 1u ? uint(max(v, 0.0)) : asuint(v); }

/// An argument by its place, as the effect's parameter takes it.
public void letterArgument(LetterDrive* d, uint slot, float v) { putArgument(d, slot, _richEffectSlotKind(d->effect, slot), v); }
public void letterArgument(LetterDrive* d, uint slot, float4 colour) { if (slot < 6u) d->args[slot] = packColour(colour); }

/// An argument by the hash of its name.
public void letterArgumentNamed(LetterDrive* d, uint name, float v)
{
    uint kind;
    uint slot = _richEffectParam(d->effect, name, kind);
    putArgument(d, slot, kind, v);
}
public void letterArgumentNamed(LetterDrive* d, uint name, float4 colour)
{
    uint kind;
    uint slot = _richEffectParam(d->effect, name, kind);
    if (slot < 6u) d->args[slot] = packColour(colour);
}

float kept(LetterDrive* d, uint back)
{
    uint at = (d->cursor + HistoryRows - min(back, HistoryRows - 1u)) % HistoryRows;
    uint word = d->history[at >> 1];
    return f16tof32((at & 1u) == 0u ? word & 0xFFFFu : word >> 16);
}

/// A drive's value `back` seconds ago.
float letterValue(LetterDrive* d, float back)
{
    if (back <= 0.0) return d->value;
    float since = max(time - d->lastTime, 0.0);
    if (back < since) return lerp(d->value, kept(d, 0u), back / since);
    float rows = min((back - since) / HistoryStep, float(HistoryRows - 1u));
    uint row = uint(rows);
    return lerp(kept(d, row), kept(d, row + 1u), rows - float(row));
}

/// How much of `fx` letter `index` gets: all of it for a tag's, and what its drive says for a reaction's.
public float effectAmount(RichEffect fx, Letters* letters, uint index)
{
    if (fx.drive == 0u) return 1.0;
    LetterDrive* d = &letters->drives[(fx.drive & 3u) - 1u];
    uint first = fx.drive >> 2;
    return letterValue(d, float(index - min(first, index)) * d->stagger);
}

/// Keeps each drive's value every 1/100 s of `time`. A clock that jumped or went back starts the history again.
public void StepLetters(ref Letters letters)
{
    for (uint i = 0u; i < 2u; i++) {
        if (letters.drives[i].effect == 0u) continue;
        float passed = time - letters.drives[i].lastTime;
        if (passed < 0.0 || passed > 4.0) {
            letters.drives[i].lastTime = time;
            passed = 0.0;
            uint2 same = uint2(f32tof16(letters.drives[i].value) & 0xFFFFu);
            for (uint w = 0u; w < HistoryRows / 2u; w++) letters.drives[i].history[w] = same.x | (same.y << 16);
        }
        uint steps = min(uint(passed / HistoryStep), HistoryRows);
        if (steps == 0u) continue;
        uint cursor = letters.drives[i].cursor;
        uint newest = letters.drives[i].history[cursor >> 1];
        float from = f16tof32((cursor & 1u) == 0u ? newest & 0xFFFFu : newest >> 16);
        for (uint s = 0u; s < steps; s++) {
            cursor = (cursor + 1u) % HistoryRows;
            uint v = f32tof16(lerp(from, letters.drives[i].value, float(s + 1u) / float(steps))) & 0xFFFFu;
            uint word = letters.drives[i].history[cursor >> 1];
            letters.drives[i].history[cursor >> 1] = (cursor & 1u) == 0u ? (word & 0xFFFF0000u) | v : (word & 0xFFFFu) | (v << 16);
        }
        letters.drives[i].cursor = cursor;
        letters.drives[i].lastTime += float(uint(passed / HistoryStep)) * HistoryStep;
    }
}
