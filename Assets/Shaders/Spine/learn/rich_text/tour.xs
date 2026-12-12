module learn.rich_text.tour;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.font.decode;
use learn.rich_text.cards;
use learn.rich_text.basics;
use learn.rich_text.sizes;
use learn.rich_text.motion;
use learn.rich_text.looks;
use learn.rich_text.typewriter;
use learn.rich_text.links;
use learn.rich_text.fonts;

// Rich text tour: seven panels, each teaching one idea. Read the panel's own file (named for it) next to the
// picture: the markup is the string at the top of that file.
//
//   basics.xs      plain text, [b] [i] [color]          looks.xs       [outline] [glow] [gradient] [bg] ...
//   sizes.xs       [size], [sup], alignment, wrapping    typewriter.xs  [speed] [wait] [reveal], cps, voice
//   motion.xs      [wave] [shake] [tornado] ...          links.xs       [link], RichState.clicked
//   fonts.xs       [font=sans], [weight], accents        cards.xs       the card look behind each panel
//
// How a piece of text gets on screen: the markup is copied into the engine's byte pool `richBytes`, and an entity
// is made that wears RichText (which bytes, how big, how fast to type), RichState (the engine's notes: the clock,
// which link was clicked), DrawRect (the box it wraps in), Target(FinalFrame) (draw to the screen) and DrawOrder
// (higher draws on top). The engine's `rich_layout` does the rest, every frame, on the GPU.
// Open: ./run.sh game --stack=learn/rich_text/tour

system rich_tour
    after rich_layout
    once
{
    // The system runs every frame, so it keeps a few numbers between frames: whether it made the panels,
    // the links' entity id + 1, the status line's id + 1, and the link last shown.
    list uint state[8];   // made, links id + 1, status id + 1, status first word, shown choice, written
    if (state[0] == 0u) {
        state[0] = 1u;
        uint at = 0u;     // where the next markup goes in richBytes, in words of 4 bytes

        let back = spawn;
        add TourBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        // The grid: four cards on the top row, three below. float4(x, y, width, height) in 1920x1080.
        float4 cells[7] = {
            float4(30.0, 30.0, 450.0, 500.0), float4(500.0, 30.0, 450.0, 500.0),
            float4(970.0, 30.0, 450.0, 500.0), float4(1440.0, 30.0, 450.0, 500.0),
            float4(30.0, 550.0, 606.0, 500.0), float4(657.0, 550.0, 606.0, 500.0), float4(1284.0, 550.0, 606.0, 500.0) };
        for (uint p = 0u; p < 7u; p++) {
            let card = spawn;
            add TourCard to card;
            add DrawRect(rect: cells[p]) to card;
            add Target(FinalFrame) to card;
            add DrawOrder(1u) to card;
        }

        // Each text sits 24 px inside its card. Copy the markup (4 bytes a word) and spawn the entity.
        // 1. Plain text.
        for (uint k = 0u; k < (TourBasicsLength + 3u) / 4u; k++) richBytes[at + k] = TourBasics[k];
        let t1 = spawn;
        add RichText(first: at * 4u, count: TourBasicsLength, size: 26.0, spacing: 1.1) to t1;
        add RichState() to t1;
        add DrawRect(rect: cells[0] + float4(24.0, 20.0, -48.0, -40.0)) to t1;
        add Target(FinalFrame) to t1;
        add DrawOrder(2u) to t1;
        at += (TourBasicsLength + 3u) / 4u;

        // 2. Sizes and layout.
        for (uint k = 0u; k < (TourSizesLength + 3u) / 4u; k++) richBytes[at + k] = TourSizes[k];
        let t2 = spawn;
        add RichText(first: at * 4u, count: TourSizesLength, size: 21.0, spacing: 1.1) to t2;
        add RichState() to t2;
        add DrawRect(rect: cells[1] + float4(24.0, 20.0, -48.0, -40.0)) to t2;
        add Target(FinalFrame) to t2;
        add DrawOrder(2u) to t2;
        at += (TourSizesLength + 3u) / 4u;

        // 3. Motion.
        for (uint k = 0u; k < (TourMotionLength + 3u) / 4u; k++) richBytes[at + k] = TourMotion[k];
        let t3 = spawn;
        add RichText(first: at * 4u, count: TourMotionLength, size: 24.0, spacing: 1.25) to t3;
        add RichState() to t3;
        add DrawRect(rect: cells[2] + float4(24.0, 20.0, -48.0, -40.0)) to t3;
        add Target(FinalFrame) to t3;
        add DrawOrder(2u) to t3;
        at += (TourMotionLength + 3u) / 4u;

        // 4. Looks.
        for (uint k = 0u; k < (TourLooksLength + 3u) / 4u; k++) richBytes[at + k] = TourLooks[k];
        let t4 = spawn;
        add RichText(first: at * 4u, count: TourLooksLength, size: 25.0, spacing: 1.25) to t4;
        add RichState() to t4;
        add DrawRect(rect: cells[3] + float4(24.0, 20.0, -48.0, -40.0)) to t4;
        add Target(FinalFrame) to t4;
        add DrawOrder(2u) to t4;
        at += (TourLooksLength + 3u) / 4u;

        // 5. The typewriter: `cps` is the speed, `voice` the sound ticked for each letter (a Sound... + 1).
        for (uint k = 0u; k < (TourTypewriterLength + 3u) / 4u; k++) richBytes[at + k] = TourTypewriter[k];
        let t5 = spawn;
        add RichText(first: at * 4u, count: TourTypewriterLength, size: 28.0, spacing: 1.15, cps: 30.0, voice: SoundTick + 1u) to t5;
        add RichState() to t5;
        add DrawRect(rect: cells[4] + float4(24.0, 20.0, -48.0, -40.0)) to t5;
        add Target(FinalFrame) to t5;
        add DrawOrder(2u) to t5;
        at += (TourTypewriterLength + 3u) / 4u;

        // 6. Links, with an empty status entity under them that the code below fills in.
        for (uint k = 0u; k < (TourLinksLength + 3u) / 4u; k++) richBytes[at + k] = TourLinks[k];
        let t6 = spawn;
        add RichText(first: at * 4u, count: TourLinksLength, size: 30.0, spacing: 1.3) to t6;
        add RichState() to t6;
        add DrawRect(rect: cells[5] + float4(24.0, 20.0, -48.0, -240.0)) to t6;
        add Target(FinalFrame) to t6;
        add DrawOrder(2u) to t6;
        state[1] = t6.id + 1u;
        at += (TourLinksLength + 3u) / 4u;

        let status = spawn;
        add RichText(first: at * 4u, count: 0u, size: 24.0) to status;
        add RichState() to status;
        add DrawRect(rect: cells[5] + float4(24.0, 330.0, -48.0, -360.0)) to status;
        add Target(FinalFrame) to status;
        add DrawOrder(2u) to status;
        state[2] = status.id + 1u;
        state[3] = at;

        // 7. The real font (placed after the room the status line may grow into): the face is chosen inside the markup with [font=sans].
        for (uint k = 0u; k < (TourFontsLength + 3u) / 4u; k++) richBytes[at + 32u + k] = TourFonts[k];
        let t7 = spawn;
        add RichText(first: (at + 32u) * 4u, count: TourFontsLength, size: 26.0, spacing: 1.15) to t7;
        add RichState() to t7;
        add DrawRect(rect: cells[6] + float4(24.0, 20.0, -48.0, -40.0)) to t7;
        add Target(FinalFrame) to t7;
        add DrawOrder(2u) to t7;
        return;
    }

    // Reacting to a click: read RichState.clicked from the links text, and when it changed, write the status
    // line's markup (a prompt, or head + the number + tail) and shorten or lengthen its `count` to match.
    // Resetting the clock makes the status line type or animate in afresh.
    if (state[1] == 0u || !has<RichState>(state[1] - 1u) || !has<RichText>(state[2] - 1u)) return;
    uint chosen = get<RichState>(state[1] - 1u).clicked;
    if (chosen == state[4] && state[5] != 0u) return;
    state[4] = chosen;
    state[5] = 1u;
    uint* bytes = richBytes.slot(0u);
    uint at = state[3] * 4u;
    uint n = 0u;
    if (chosen == 0u) {
        for (uint k = 0u; k < TourLinksPromptLength; k++) richPut(bytes, at + n++, richPacked(TourLinksPrompt[k >> 2u], k));
    } else {
        for (uint k = 0u; k < TourLinksHeadLength; k++) richPut(bytes, at + n++, richPacked(TourLinksHead[k >> 2u], k));
        richPut(bytes, at + n++, 48u + chosen % 10u);
        for (uint k = 0u; k < TourLinksTailLength; k++) richPut(bytes, at + n++, richPacked(TourLinksTail[k >> 2u], k));
    }
    at<RichText>(state[2] - 1u)->count = n;
    at<RichState>(state[2] - 1u)->clock = 0.0;
}
