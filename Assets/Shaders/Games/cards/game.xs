// A card game that is all render graph: drag a card from your hand onto the table to play it for its points. One pass
// is the rules, the draws are the looks, the host only shapes the words. Open it with: ./run.sh shaders --open=Games/cards
import ui;
import xanadu.text;     // text("...") for the score written here

const uint Hand = 5;
const uint Kinds = 6;
const float2 CardSize = float2(150, 212);
const Rect Table = Rect(55, 84, 905, 300);
const Rect Deal = Rect(770, 22, 905, 66);

struct Card
{
    float2 at;          // its top left
    uint kind;
};

struct Game
{
    uint started;
    uint score;
    uint played;        // the kind last played, plus one
    uint dragging;      // the slot dragged, plus one
    uint draws;         // cards dealt so far: the shuffle
    float2 grab;        // where on the card it was taken
    uint order[Hand];   // slots, back to front
    Card cards[Hand];
};

list Game games[1];

[Screen(960, 540)] inbox Screen table;

[Words("Dragon", "Knight", "Healer", "Archer", "Wizard", "Goblin", 22, bold)] inbox Glyph names;
[Words("Breathes fire over the whole table. Worth five points.",
    "Holds the line and keeps its word. Worth three points.",
    "Mends the wounded after a long fight. Worth two points.",
    "Strikes from the back row, quietly. Worth two points.",
    "Bends the rules when nobody is looking. Worth four points.",
    "Small, rude and surprisingly useful. Worth one point.", 16, regular, 126)] inbox Glyph texts;
[Words("Drop a card here", 22)] inbox Glyph hint;
[Words("New hand", 20, bold)] inbox Glyph dealLabel;

// What the GPU writes, shaped for it.
outbox uint status[64];
[Typeset(status, 28, bold)] inbox Glyph statusText;

uint points(uint kind)
{
    uint worth[Kinds] = { 5, 3, 2, 2, 4, 1 };
    return worth[kind];
}

float4 tint(uint kind)
{
    float4 tints[Kinds] = {
        float4(0.70, 0.22, 0.20, 1), float4(0.24, 0.38, 0.66, 1), float4(0.20, 0.55, 0.40, 1),
        float4(0.55, 0.45, 0.18, 1), float4(0.45, 0.27, 0.65, 1), float4(0.36, 0.48, 0.22, 1),
    };
    return tints[kind];
}

float2 home(uint slot) => float2(73 + slot * 166, 316);
Rect cardRect(Card card) => Rect(card.at, card.at + CardSize);

/// A new card in `slot`, sliding in from the deck at the bottom right.
void deal(inout Game g, uint slot)
{
    uint h = (++g.draws) * 2654435761u;
    g.cards[slot].kind = (h >> 13) % Kinds;
    g.cards[slot].at = float2(960, 540);
}

/// The slot moves to the front.
void raise(inout Game g, uint slot)
{
    uint to = 0;
    for (uint i = 0; i < Hand; i++)
        if (g.order[i] != slot)
            g.order[to++] = g.order[i];
    g.order[Hand - 1] = slot;
}

/// The rules: a press takes a card, a drop on the table plays it, the deal button deals a new hand.
system play once reads table writes games, status
{
    Screen s = table[0];
    Game g = games[0];
    if (g.started == 0)
    {
        g.started = 1;
        for (uint slot = 0; slot < Hand; slot++)
        {
            g.order[slot] = slot;
            deal(g, slot);
        }
    }

    // Take the front-most card under the press.
    if (s.pressed)
        for (uint n = Hand; n > 0; n--)
        {
            uint slot = g.order[n - 1];
            if (!cardRect(g.cards[slot]).holds(s.pressedAt))
                continue;
            g.dragging = slot + 1;
            g.grab = s.pressedAt - g.cards[slot].at;
            raise(g, slot);
            break;
        }

    if (g.dragging != 0)
    {
        uint slot = g.dragging - 1;
        g.cards[slot].at = s.at - g.grab;
        if (!s.held)
        {
            if (Table.holds(g.cards[slot].at + CardSize * 0.5))
            {
                g.score += points(g.cards[slot].kind);
                g.played = g.cards[slot].kind + 1;
                deal(g, slot);
            }
            g.dragging = 0;
        }
    }

    if (s.clicked(Deal))
        for (uint slot = 0; slot < Hand; slot++)
            deal(g, slot);

    for (uint slot = 0; slot < Hand; slot++)
        if (g.dragging != slot + 1)
            g.cards[slot].at = lerp(g.cards[slot].at, home(slot), 1 - exp(-dt * 14));

    games[0] = g;

    uint at = glyphs.write(status, 0, text("Score "));
    Text number = Text();
    number.append(g.score);
    at = glyphs.write(status, at, number);
    if (g.played != 0)
    {
        Text kinds[Kinds] = { text("Dragon"), text("Knight"), text("Healer"), text("Archer"), text("Wizard"), text("Goblin") };
        at = glyphs.write(status, at, text("  -  played "));
        glyphs.write(status, at, kinds[g.played - 1]);
    }
}

// ---- The table: felt, the drop area, the button and the score ---------------------------------------------------

const uint Felt = 0, Area = 1, Button = 2;

system surface each k < 3 reads table, games
{
    ItemVertex corner(uint n)
    {
        Screen s = table[0];
        Rect r = k == Felt ? Rect(float2(0), s.size) : k == Area ? Table : Deal;
        return s.quad(item.corner(n), r);
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge tableLook(i) into frame;
    }
}

float4 tableLook(ItemInput i)
{
    Screen s = table[0];
    Game g = games[0];
    if (copy == Felt)
        return float4(0.07, 0.17, 0.13, 1);
    if (copy == Area)
    {
        bool aiming = g.dragging != 0 && Table.holds(g.cards[g.dragging - 1].at + CardSize * 0.5);
        return float4(1, 1, 1, s.box(i.local, Table.size, 18) * (aiming ? 0.18 : 0.06));
    }
    bool down = s.held && Deal.holds(s.pressedAt) && s.over(Deal);
    float4 face = down ? float4(0.75, 0.56, 0.12, 1) : s.over(Deal) ? float4(1.0, 0.82, 0.36, 1) : float4(0.95, 0.74, 0.22, 1);
    return float4(face.rgb, s.box(i.local, Deal.size, 10));
}

// Three strings of fixed and typeset words, 64 letters each.
Glyph word(uint which, uint nth)
{
    if (which == 0)
        return glyphs.get(hint, 0, nth);
    if (which == 1)
        return glyphs.get(dealLabel, 0, nth);
    return glyphs.get(statusText, 0, nth);
}

system tableWords after surface each k < 3 * 64 reads table, hint, dealLabel, statusText
{
    ItemVertex corner(uint n)
    {
        uint which = k / 64, nth = k % 64;
        Glyph g = word(which, nth);
        float2 at = which == 0 ? Table.centre - g.run * 0.5 : which == 1 ? Deal.centre - g.run * 0.5 : float2(55, 26);
        return table[0].glyph(item.corner(n), g, nth, at);
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge wordLook(i) into frame;
    }
}

float4 wordLook(ItemInput i)
{
    uint which = copy / 64;
    float4 colour = which == 0 ? float4(1, 1, 1, 0.35) : which == 1 ? float4(0.12, 0.10, 0.05, 1) : float4(1, 1, 1, 1);
    return float4(colour.rgb, colour.a * table[0].ink(word(which, copy % 64), i.local));
}

// ---- The cards, back to front: a body, then its name, then its text ---------------------------------------------

const uint NameAt = 1;
const uint TextAt = 11;
const uint Parts = 75;

Card shown(uint n) => games[0].cards[games[0].order[n]];

Glyph letter(Card card, uint part) =>
    part < TextAt ? glyphs.get(names, card.kind, part - NameAt) : glyphs.get(texts, card.kind, part - TextAt);

system cards after tableWords each k < Hand * Parts reads table, games, names, texts
{
    ItemVertex corner(uint n)
    {
        ItemVertex v = item.corner(n);
        Screen s = table[0];
        Card card = shown(k / Parts);
        uint part = k % Parts;
        if (part == 0)
            return s.quad(v, cardRect(card));
        Glyph g = letter(card, part);
        if (part < TextAt)
            return s.glyph(v, g, part - NameAt, card.at + float2(CardSize.x * 0.5 - g.run.x * 0.5, 14));
        return s.glyph(v, g, part - TextAt, card.at + float2(12, 104));
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge cardLook(i) into frame;
    }
}

float4 cardLook(ItemInput i)
{
    Screen s = table[0];
    Card card = shown(copy / Parts);
    uint part = copy % Parts;
    if (part == 0)
    {
        float4 kind = tint(card.kind);
        float inside = s.box(i.local - 3, CardSize - 6, 10);
        float3 face = i.local.y < 92 ? kind.rgb : float3(0.93, 0.91, 0.85);
        // A pip for each point, under the name.
        for (uint p = 0; p < points(card.kind); p++)
            face = lerp(face, float3(1, 0.86, 0.35), s.box(i.local - float2(75 - points(card.kind) * 11 + p * 22 + 4, 56), float2(14), 7));
        bool lit = cardRect(card).holds(s.at);
        float3 edge = lit ? float3(1, 0.86, 0.35) : float3(0.05);
        return float4(lerp(edge, face, inside), s.box(i.local, CardSize, 12));
    }
    float4 colour = part < TextAt ? float4(1, 1, 1, 1) : float4(0.13, 0.12, 0.11, 1);
    return float4(colour.rgb, s.ink(letter(card, part), i.local));
}
