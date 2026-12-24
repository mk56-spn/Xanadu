module engine.rich.own;
using engine.rich.glyphs;
using engine.rich.pose;

// Effects a game writes itself. No engine program holds their code, so rich text is built once, with the engine, whatever
// a game adds: the game describes them here (RichOwnEffect), and poses the letters that wear one itself (RichOwnLetter),
// both in steps XSlang.Frames.RichEffects writes into it. One that colours has a look of the game's own as well.

/// What laying out reads of an effect: its FNV-1a id, its kinds, and each parameter's name, type and default.
public struct RichOwnEffect {
    uint id;
    uint kinds;
    uint names[6];
    uint types[6];
    uint defaults[6];
};

public const uint MostOwnEffects = 32;
public pool Buffer richOwnEffects { type: RichOwnEffect, rows: 32 };

/// What a game's own effects do to a letter, at its glyph's row: where it stands, and how far what is drawn of it reaches.
public struct RichOwnLetter {
    RichPose pose;
    RichReach under;
    RichReach ink;
};

public pool Buffer richOwnLetters { type: RichOwnLetter, rows: 16 };

/// `told` is the time of the frame the game last described them in: a world whose game has none any more reads none.
public singleton RichOwn { uint count; uint version; float told; }

public uint ownVersion() { return RichOwn.told == time ? RichOwn.version : 0u; }

bool findOwn(uint id, out uint row)
{
    row = 0u;
    if (RichOwn.told != time) return false;
    for (; row < min(RichOwn.count, MostOwnEffects); row++) if (richOwnEffects[row].id == id) return true;
    return false;
}

public uint ownKinds(uint id)
{
    uint row;
    return findOwn(id, row) ? richOwnEffects[row].kinds | RichKindOwn : 0u;
}

public void ownDefaults(uint id, inout uint args[6])
{
    uint row;
    if (!findOwn(id, row)) return;
    for (uint k = 0u; k < 6u; k++) args[k] = richOwnEffects[row].defaults[k];
}

/// A parameter's place by the hash of its name, 0 for the first's; 6 for none.
public uint ownParam(uint id, uint name, out uint kind)
{
    kind = 0u;
    uint row;
    if (!findOwn(id, row)) return 6u;
    for (uint k = 0u; k < 6u; k++) {
        uint its = richOwnEffects[row].names[k];
        if (its == 0u || name != 0u && its != name) continue;
        kind = richOwnEffects[row].types[k];
        return k;
    }
    return 6u;
}

public uint ownSlotKind(uint id, uint slot)
{
    uint row;
    return slot < 6u && findOwn(id, row) ? richOwnEffects[row].types[slot] : 0u;
}
