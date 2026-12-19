module misc.text_input;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.rich.edit;
use engine.font.decode;

// Text input on engine.rich.edit: a name field (Source Sans, shaped) and a chat box (the mono strip) whose submitted
// lines go into a rich text log above it, the sender's name in gold. Enter on the name greets you and moves on to the
// chat; Enter in the chat sends the line and empties the field. Typed brackets stay plain text in the log.
// Open: ./run.sh game --stack=misc/text_input

/// 1: at the start the demo types a short script itself (into the name, then the chat, ending on a selection), so a
/// shot shows the fields working; it stops at the first real key or click. 0: off.
[Default(1)] uniform uint textInputScript;

public tag TiBackdrop;
public tag TiCard;
public tag TiBox;

/// A field box's light: how lit its focus ring is, and how far it shows as submitted (each 0..1, eased by the demo).
public component TiRing {
    float lit;
    float done;
}

string TiTitle = "[font=sans][size=58][b][gradient=#ffe27a to=#ff7ab8]Join the room[/gradient][/b][/size]\n"
    "[size=25][color=#9aa3c7]Every field here is typed, laid and drawn on the GPU.[/color][/size]";
string TiNameLabel = "[font=sans][b][color=#cfd6ff]Your name[/color][/b]   [size=21][color=#7d86ab]24 characters at most[/color][/size]";
string TiNameHint = "[color=#6d7699]Who are you?[/color]";
string TiNameStart = "Ada";
string TiPrompt = "[font=sans][color=#8a93b8]Press [b][color=#cfd6ff]Enter[/color][/b] to join the chat.[/color]";
string TiHelloHead = "[font=sans][color=mint][icon=check][/color] Welcome, [b][color=#ffd36b]";
string TiHelloTail = "[/color][/b]! Say hello on the right.";
string TiHelp = "[font=sans][size=22][color=#9aa3c7][b][color=#cfd6ff]Keys[/color][/b]\n"
    "[indent=26][*]click or drag to place the caret; double click takes a word\n"
    "[*]shift with any move selects; ctrl moves by words; ctrl+A takes all\n"
    "[*]home and end, backspace and delete; a held key repeats\n"
    "[*]escape or a click outside lets go of the field\n"
    "[*]typed brackets stay plain: [lb]b[rb] is not bold[/indent][/color][/size]";
string TiHeader = "[font=sans][size=34][b][color=#e8ebff]# lobby[/color][/b][/size]   [size=22][color=#7d86ab]3 online[/color][/size]";
string TiLogStart = "[color=#7d86ab][i]Mira joined the room[/i][/color]\n"
    "[b][color=#9fe8ff]Mira:[/color][/b] anyone up for a [wave amp=3][color=#ffb3e6]rhythm battle[/color][/wave]?";
string TiChatHint = "[color=#6d7699]Message #lobby[/color]";
string TiFrom = "[b][color=#ffd36b]";
string TiNameEnd = ":[/color][/b] ";
string TiGuest = "guest";
// the script: text typed as it stands, \x01 Enter, \x02 shift+ctrl+left, \x03 a click at TiClick (through textHit, as
// text_point places the caret from the pointer)
string TiScript = " Lovelace\x01Hi all! Brackets [stay] plain: [b]not bold[/b]\x01ready for a rhythm battle?\x03\x02";
static const float2 TiClick = float2(1272.0, 824.0);

// where everything sits in richBytes (bytes)
static const uint TiNameAt = 0u;
static const uint TiNameHintAt = 128u;
static const uint TiChatAt = 256u;
static const uint TiChatHintAt = 768u;
static const uint TiStatusAt = 1024u;
static const uint TiLogAt = 2048u;
static const uint TiLogRoom = 8192u;
static const uint TiFixedAt = 10240u;

/// The key that types `c` (| TextShift), 0 for none.
uint tiKeyFor(uint c)
{
    for (uint code = 4u; code <= 56u; code++) {
        if (textChar(code, false, false) == c) return code;
        if (textChar(code, true, false) == c) return code | TextShift;
    }
    return 0u;
}

/// Copies a field's text (escaped already) to `to`; `n` bytes.
uint tiCopy(uint* bytes, uint to, uint from, uint n)
{
    for (uint k = 0u; k < n; k++) richPut(bytes, to + k, richByte(bytes, from + k));
    return n;
}

/// One thread: spawns the screen the first frame; then each frame the script's next key, the name's greeting and
/// the chat's sent lines.
system text_input
    after text_typed
    once
{
    list uint state[16];   // made, name, chat, status, log, name box, chat box (id + 1 each), script at, frame,
                           // script live, greeting shown, log length

    uint* bytes = richBytes.slot(0u);
    if (state[0] == 0u) {
        state[0] = 1u;
        let back = spawn;
        add TiBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        float4 cards[2] = { float4(110.0, 130.0, 720.0, 820.0), float4(880.0, 130.0, 930.0, 820.0) };
        for (uint c = 0u; c < 2u; c++) {
            let card = spawn;
            add TiCard to card;
            add DrawRect(rect: cards[c]) to card;
            add Target(FinalFrame) to card;
            add DrawOrder(1u) to card;
        }

        // the fixed texts, one after another from TiFixedAt
        uint at = TiFixedAt / 4u;
        for (uint k = 0u; k < (TiTitleLength + 3u) / 4u; k++) richBytes[at + k] = TiTitle[k];
        let title = spawn;
        add RichText(first: at * 4u, count: TiTitleLength, size: 30.0, spacing: 1.1, face: 1u) to title;
        add RichState() to title;
        add DrawRect(rect: float4(160.0, 170.0, 640.0, 140.0)) to title;
        add Target(FinalFrame) to title;
        add DrawOrder(2u) to title;
        at += (TiTitleLength + 3u) / 4u;

        for (uint k = 0u; k < (TiNameLabelLength + 3u) / 4u; k++) richBytes[at + k] = TiNameLabel[k];
        let label = spawn;
        add RichText(first: at * 4u, count: TiNameLabelLength, size: 26.0, face: 1u) to label;
        add RichState() to label;
        add DrawRect(rect: float4(164.0, 340.0, 620.0, 40.0)) to label;
        add Target(FinalFrame) to label;
        add DrawOrder(2u) to label;
        at += (TiNameLabelLength + 3u) / 4u;

        for (uint k = 0u; k < (TiHelpLength + 3u) / 4u; k++) richBytes[at + k] = TiHelp[k];
        let help = spawn;
        add RichText(first: at * 4u, count: TiHelpLength, size: 22.0, spacing: 1.2, face: 1u) to help;
        add RichState() to help;
        add DrawRect(rect: float4(164.0, 600.0, 620.0, 320.0)) to help;
        add Target(FinalFrame) to help;
        add DrawOrder(2u) to help;
        at += (TiHelpLength + 3u) / 4u;

        for (uint k = 0u; k < (TiHeaderLength + 3u) / 4u; k++) richBytes[at + k] = TiHeader[k];
        let header = spawn;
        add RichText(first: at * 4u, count: TiHeaderLength, size: 30.0, face: 1u) to header;
        add RichState() to header;
        add DrawRect(rect: float4(930.0, 170.0, 830.0, 50.0)) to header;
        add Target(FinalFrame) to header;
        add DrawOrder(2u) to header;

        // the name field: Source Sans, a hint while empty, prefilled, focused first
        for (uint k = 0u; k < (TiNameStartLength + 3u) / 4u; k++) richBytes[TiNameAt / 4u + k] = TiNameStart[k];
        for (uint k = 0u; k < (TiNameHintLength + 3u) / 4u; k++) richBytes[TiNameHintAt / 4u + k] = TiNameHint[k];
        let nameBox = spawn;
        add TiBox to nameBox;
        add TiRing() to nameBox;
        add DrawRect(rect: float4(150.0, 380.0, 640.0, 108.0)) to nameBox;
        add Target(FinalFrame) to nameBox;
        add DrawOrder(2u) to nameBox;
        state[5] = nameBox.id + 1u;
        let name = spawn;
        add RichText(first: TiNameAt, count: TiNameStartLength, size: 34.0, colour: float4(0.95, 0.96, 1.0, 1.0), face: 1u) to name;
        add RichState() to name;
        add TextEdit(at: TiNameAt, room: 128u, length: TiNameStartLength, most: 24u, hint: TiNameHintAt, hintLength: TiNameHintLength,
            caret: TiNameStartLength, anchor: TiNameStartLength, pad: 16.0, caretColour: float4(1.0, 0.85, 0.45, 1.0), voice: SoundTick + 1u) to name;
        add TextFocus to name;
        add DrawRect(rect: float4(190.0, 411.0, 560.0, 46.0)) to name;
        add Target(FinalFrame) to name;
        add DrawOrder(3u) to name;
        state[1] = name.id + 1u;

        let status = spawn;
        add RichText(first: TiStatusAt, count: 0u, size: 26.0, face: 1u) to status;
        add RichState() to status;
        add DrawRect(rect: float4(164.0, 510.0, 620.0, 44.0)) to status;
        add Target(FinalFrame) to status;
        add DrawOrder(2u) to status;
        state[3] = status.id + 1u;
        state[10] = 2u;   // nothing written yet

        // the chat: its log (rich text, the lines sent) and its field (the mono strip)
        for (uint k = 0u; k < (TiLogStartLength + 3u) / 4u; k++) richBytes[TiLogAt / 4u + k] = TiLogStart[k];
        let log = spawn;
        add RichText(first: TiLogAt, count: TiLogStartLength, size: 28.0, spacing: 1.25, colour: float4(0.88, 0.9, 1.0, 1.0), face: 1u) to log;
        add RichState() to log;
        add DrawRect(rect: float4(930.0, 250.0, 830.0, 520.0)) to log;
        add Target(FinalFrame) to log;
        add DrawOrder(2u) to log;
        state[4] = log.id + 1u;
        state[11] = TiLogStartLength;

        for (uint k = 0u; k < (TiChatHintLength + 3u) / 4u; k++) richBytes[TiChatHintAt / 4u + k] = TiChatHint[k];
        let chatBox = spawn;
        add TiBox to chatBox;
        add TiRing() to chatBox;
        add DrawRect(rect: float4(910.0, 774.0, 870.0, 140.0)) to chatBox;
        add Target(FinalFrame) to chatBox;
        add DrawOrder(2u) to chatBox;
        state[6] = chatBox.id + 1u;
        let chat = spawn;
        add RichText(first: TiChatHintAt, count: TiChatHintLength, size: 30.0, colour: float4(0.92, 0.94, 1.0, 1.0)) to chat;
        add RichState() to chat;
        add TextEdit(at: TiChatAt, room: 480u, length: 0u, most: 80u, hint: TiChatHintAt, hintLength: TiChatHintLength, pad: 16.0,
            caretColour: float4(0.55, 0.85, 1.0, 1.0), selectColour: float4(0.3, 0.6, 1.0, 0.5), voice: SoundTick + 1u) to chat;
        add DrawRect(rect: float4(950.0, 804.0, 790.0, 84.0)) to chat;
        add Target(FinalFrame) to chat;
        add DrawOrder(3u) to chat;
        state[2] = chat.id + 1u;
        state[9] = textInputScript;
        return;
    }
    uint nameId = state[1] - 1u, chatId = state[2] - 1u;
    if (!has<TextEdit>(nameId) || !has<TextEdit>(chatId) || !has<RichText>(state[3] - 1u) || !has<RichText>(state[4] - 1u)) return;
    state[8]++;

    // the script: a key every fourth frame, until it ends or the player does anything
    uint input = input_ingest.state[0];
    if (input != 0u && has<KeyBits>(input - 1u) && has<Pointer>(input - 1u)) {
        KeyBits k = get<KeyBits>(input - 1u);
        bool touched = any(k.pressed != 0u) || any(k.pressedHigh != 0u) || get<Pointer>(input - 1u).pressed != 0u;
        if (touched) state[9] = 0u;
    }
    if (state[9] != 0u && state[8] > 20u && state[8] % 4u == 0u) {
        if (state[7] >= TiScriptLength) state[9] = 0u;
        else {
            uint c = richPacked(TiScript[state[7] >> 2u], state[7]);
            state[7]++;
            if (c == 3u && has<DynamicMesh>(chatId)) {
                DynamicMesh m = get<DynamicMesh>(chatId);
                TextEdit* ce = at<TextEdit>(chatId);
                uint hit = textHit((RichGlyph*)m.base, ce->length > 0u ? m.count / 3u : 0u, ce->length, TiClick);
                ce->caret = hit;
                ce->anchor = hit;
                ce->moved = 0.0;
            } else {
                text_keys.typed[1] = c == 1u ? KeyReturn : c == 2u ? KeyLeft | TextShift | TextCtrl : tiKeyFor(c);
                text_keys.typed[0] = 1u;
            }
        }
    }

    // the name: greeted once it is submitted (and the chat takes the keyboard), the prompt again once edited
    bool named = has<TextSubmitted>(nameId);
    TextEdit nameEd = get<TextEdit>(nameId);
    if ((named ? 1u : 0u) != state[10]) {
        state[10] = named ? 1u : 0u;
        uint n = 0u;
        if (named) {
            for (uint k = 0u; k < TiHelloHeadLength; k++) richPut(bytes, TiStatusAt + n++, richPacked(TiHelloHead[k >> 2u], k));
            n += tiCopy(bytes, TiStatusAt + n, nameEd.at, nameEd.length);
            for (uint k = 0u; k < TiHelloTailLength; k++) richPut(bytes, TiStatusAt + n++, richPacked(TiHelloTail[k >> 2u], k));
            Entity ne = entityOf(nameId);
            Entity ce = entityOf(chatId);
            if (has<TextFocus>(nameId)) remove TextFocus from ne;
            if (!has<TextFocus>(chatId)) add TextFocus to ce;
        } else {
            for (uint k = 0u; k < TiPromptLength; k++) richPut(bytes, TiStatusAt + n++, richPacked(TiPrompt[k >> 2u], k));
        }
        at<RichText>(state[3] - 1u)->count = n;
        at<RichState>(state[3] - 1u)->clock = 0.0;
    }

    // the chat: a sent line goes to the end of the log (the oldest lines go once it is too tall), the field empties
    uint logLength = state[11];
    if (has<TextSubmitted>(chatId)) {
        TextEdit* chat = at<TextEdit>(chatId);
        if (chat->length > 0u && logLength + chat->length + 160u < TiLogRoom) {
            uint n = logLength;
            richPut(bytes, TiLogAt + n++, 10u);
            for (uint k = 0u; k < TiFromLength; k++) richPut(bytes, TiLogAt + n++, richPacked(TiFrom[k >> 2u], k));
            if (nameEd.length > 0u) n += tiCopy(bytes, TiLogAt + n, nameEd.at, nameEd.length);
            else for (uint k = 0u; k < TiGuestLength; k++) richPut(bytes, TiLogAt + n++, richPacked(TiGuest[k >> 2u], k));
            for (uint k = 0u; k < TiNameEndLength; k++) richPut(bytes, TiLogAt + n++, richPacked(TiNameEnd[k >> 2u], k));
            n += tiCopy(bytes, TiLogAt + n, chat->at, chat->length);
            logLength = n;
        }
        chat->length = 0u;
        chat->caret = 0u;
        chat->anchor = 0u;
        Entity ce = entityOf(chatId);
        remove TextSubmitted from ce;
    }
    // too tall for the log's box: its first line goes
    if (get<RichState>(state[4] - 1u).height > 520.0) {
        uint cut = 0u;
        while (cut < logLength && richByte(bytes, TiLogAt + cut) != 10u) cut++;
        if (cut < logLength) {
            cut++;
            for (uint k = cut; k < logLength; k++) richPut(bytes, TiLogAt + k - cut, richByte(bytes, TiLogAt + k));
            logLength -= cut;
        }
    }
    state[11] = logLength;
    at<RichText>(state[4] - 1u)->count = logLength;

    // the boxes' rings follow their fields
    float ease = saturate(dt * 12.0);
    TiRing* nr = at<TiRing>(state[5] - 1u);
    nr->lit = lerp(nr->lit, has<TextFocus>(nameId) ? 1.0 : 0.0, ease);
    nr->done = lerp(nr->done, named ? 1.0 : 0.0, ease);
    TiRing* cr = at<TiRing>(state[6] - 1u);
    cr->lit = lerp(cr->lit, has<TextFocus>(chatId) ? 1.0 : 0.0, ease);
    cr->done = 0.0;
}

float tiRound(float2 q, float2 half, float r)
{
    float2 d = abs(q) - (half - r);
    return length(max(d, float2(0.0, 0.0))) + min(max(d.x, d.y), 0.0) - r;
}

float tiHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

/// Dusk behind the cards: a deep gradient, two slow soft lights and a fine grain.
system text_input_backdrop
    each fragment px of entity e with TiBackdrop
{
    float2 uv = px.uv;
    float3 col = lerp(float3(0.05, 0.04, 0.12), float3(0.015, 0.02, 0.05), uv.y);
    float2 a = float2(0.25 + 0.05 * sin(time * 0.13), 0.2);
    float2 b = float2(0.8, 0.85 + 0.04 * cos(time * 0.11));
    float2 p = float2(uv.x * 1.7778, uv.y);
    col += float3(0.30, 0.12, 0.36) * exp(-length(p - float2(a.x * 1.7778, a.y)) * 2.6) * 0.45;
    col += float3(0.05, 0.22, 0.34) * exp(-length(p - float2(b.x * 1.7778, b.y)) * 2.2) * 0.45;
    col += (tiHash(floor(px.local) + floor(time * 24.0)) - 0.5) * 0.012;
    merge float4(col, 1.0) into e.target with blend mix;
}

/// A card: a rounded glassy panel with a soft shadow and a faint top light.
system text_input_card
    each fragment px of entity e with TiCard
{
    float2 half = px.rectSize * 0.5;
    float d = tiRound(px.local, half, 28.0);
    float fill = saturate(0.5 - d);
    float t = saturate(px.uv.y);
    float3 c = lerp(float3(0.11, 0.10, 0.22), float3(0.06, 0.06, 0.13), t);
    float rim = saturate(1.0 - abs(d + 1.0));
    c = lerp(c, float3(0.42, 0.40, 0.75), rim * (0.55 - 0.35 * t));
    merge float4(c, fill * 0.92) into e.target with blend mix;
}

/// A field's box: a recessed well, its ring lit while the field has the keyboard (gold for the name, sky for the
/// chat by where it is), mint once submitted, with a glow round it.
system text_input_box
    each fragment px of entity e (in TiRing ring, in DrawRect r) with TiBox
{
    float2 half = px.rectSize * 0.5 - 16.0;
    float d = tiRound(px.local, half, 18.0);
    float fill = saturate(0.5 - d);
    float3 well = lerp(float3(0.025, 0.025, 0.06), float3(0.05, 0.05, 0.11), px.uv.y);
    float3 lit = r.rect.x < 600.0 ? float3(1.0, 0.8, 0.4) : float3(0.45, 0.8, 1.0);
    float3 ringCol = lerp(lerp(float3(0.28, 0.28, 0.48), lit, ring.lit), float3(0.45, 1.0, 0.75), ring.done);
    float width = 1.5 + 1.0 * max(ring.lit, ring.done);
    float rim = saturate(width - abs(d + width));
    float glow = exp(-max(d, 0.0) * 0.25) * (1.0 - fill) * 0.45 * max(ring.lit, ring.done);
    float3 c = lerp(well, ringCol, rim);
    float a = max(fill * 0.95, rim);
    merge float4(lerp(ringCol, c, saturate(a * 1.5)), max(a, glow)) into e.target with blend mix;
}
