module learn.relations;
use engine.item;
import xanadu.art;

// Relations (Docs/xslang/spine.md §9.4f). Six holders, a row each, their colour on the left. A buff is a relation keyed
// by its kind: every so often a holder is given one at random (a kind it has already is replaced, its timer full again)
// and a thread a buff runs it down and removes it at zero. A row draws its buffs in key order, a bar each, the bright
// part what is left. On the right, each holder's aims, a link relation keyed by the target entity, a square coloured by
// the target's row. The last holder is despawned for one second in every four: its buffs go with it, and so does every
// aim at it.

relation Buff by kind { uint kind; float left; float total; }
relation Aim[64] by target { Entity target; uint row; }

public tag Holder;
component Place { uint index; }

const uint Holders = 6u;
const uint Kinds = 8u;

uint relationsHash(uint x) { x ^= x >> 16u; x *= 0x7feb352du; x ^= x >> 15u; x *= 0x846ca68bu; x ^= x >> 16u; return x; }
float3 relationsHue(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.0, 0.33, 0.67))); }

/// One thread: spawns the holders and lays out their rows; the last one goes away for a second in every four.
system relations_start once
{
    list uint holders[6]; // each row's entity id + 1, 0 while it is away

    bool away = frac(time / 4.0) > 0.75;
    for (uint r = 0u; r < Holders; r++)
    {
        float4 rect = float4(screenSize.x * 0.06, screenSize.y * (0.08 + 0.145 * float(r)), screenSize.x * 0.88, screenSize.y * 0.115);
        if (holders[r] == 0u)
        {
            if (r == Holders - 1u && away)
                continue;
            let s = spawn;
            add Holder to s;
            add Place(index: r) to s;
            add DrawRect(rect: rect) to s;
            add Target(FinalFrame) to s;
            add DrawOrder(0u) to s;
            holders[r] = s.id + 1u;
        }
        else if (r == Holders - 1u && away)
        {
            Entity gone = entityOf(holders[r] - 1u);
            despawn gone;
            holders[r] = 0u;
        }
        else
            at<DrawRect>(holders[r] - 1u)->rect = rect;
    }
}

/// Now and then a holder is given a buff of a kind at random: one it has already is replaced, its timer full again.
system relations_give each entity e (in Place p) with Holder
{
    uint h = relationsHash(frameIndex * 7919u + p.index * 104729u);
    if ((h % 18u) != 0u)
        return;
    float total = 1.5 + float((h >> 16u) % 100u) * 0.045;
    add Buff(kind: (h >> 8u) % Kinds, left: total, total: total) to e;
}

/// A thread a buff: runs it down and removes it at zero.
system relations_tick each relation b of Buff of entity e
{
    b.left -= dt;
    if (b.left <= 0.0)
        remove Buff[b.kind] from e;
}

/// Each holder aims at two others while they are there.
system relations_aim each entity e (in Place p) with Holder
{
    for (uint k = 1u; k <= 2u; k++)
    {
        uint q = (p.index + 2u * k + 1u) % Holders;
        uint id = relations_start.holders[q];
        if (id == 0u)
            continue;
        Entity t = entityOf(id - 1u);
        if (!has<Aim>(e, t))
            add Aim(target: t, row: q) to e;
    }
}

system relations_look
    each fragment px of entity e (in Place p) with Holder
{
    ItemInput i = itemInput(px);
    float2 uv = i.uv;
    float3 rgb = float3(0.05, 0.05, 0.06);
    if (uv.x < 0.02)
        rgb = relationsHue(float(p.index) / float(Holders));
    else if (uv.x < 0.79)
    {
        let buffs = relations<Buff>(e);
        float x = (uv.x - 0.03) / 0.76 * float(Kinds);
        uint slot = uint(max(x, 0.0));
        float f = frac(x);
        if (x >= 0.0 && slot < buffs.count && f > 0.05 && f < 0.95 && uv.y > 0.18 && uv.y < 0.82)
        {
            Buff b = buffs[slot];
            float3 hue = relationsHue(float(b.kind) / float(Kinds));
            float fill = saturate(b.left / max(b.total, 0.001));
            rgb = (f - 0.05) / 0.9 < fill ? hue : hue * 0.2;
        }
    }
    else
    {
        let aims = relations<Aim>(e);
        float x = (uv.x - 0.81) / 0.19 * 4.0;
        uint slot = uint(max(x, 0.0));
        float f = frac(x);
        if (x >= 0.0 && slot < aims.count && f > 0.2 && f < 0.8 && uv.y > 0.25 && uv.y < 0.75)
            rgb = relationsHue(float(aims[slot].row) / float(Holders));
    }
    merge float4(rgb, 1.0) into e.target with blend mix;
}
