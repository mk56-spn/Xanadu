// Interactive GPU Arena Menu: load any of the 7 biomes (including City and Sewer), step/roll map seeds, re-solve the entire
// arena into the resident VRAM world buffer, inspect live VRAM buffer stats, and toggle Stencil Shadows / AO / Beat Lights.
// Press Escape or M (or click the top-right MENU pill) to open; click PLAY or press Escape/M to return.

/// Show the interactive Arena Menu immediately (0 = toggle with M / Escape, 1 = force open).
[Default(0)] uniform int showMenu;

static const uint MenuParts = 17;

bool isMenuOpen() => showMenu != 0 || vramWorld.menuOpen != 0u;

/// Helper: Rect from top-left (x, y) and size (w, h) in 1920 x 1080 screen units.
Rect boxRect(float x, float y, float w, float h) => Rect(x, y, x + w, y + h);

/// Layout of each menu element in 1920 x 1080 screen units.
Rect menuRect(uint part)
{
    if (part == 0u) return boxRect(460, 160, 1000, 760);         // main card
    if (part == 1u) return boxRect(620, 298, 680, 60);           // PLAY / RESUME
    // 2..8: 7 biome cards (4 top row + 3 bottom row)
    if (part >= 2u && part <= 5u)
    {
        uint col = part - 2u;
        return boxRect(508 + float(col) * 230, 412, 212, 68);
    }
    if (part >= 6u && part <= 8u)
    {
        uint col = part - 6u;
        return boxRect(508 + float(col) * 308, 496, 290, 68);
    }
    // 9..12: Map seed & VRAM solver controls
    if (part == 9u)  return boxRect(508, 628, 148, 56);          // < PREV
    if (part == 10u) return boxRect(672, 628, 256, 56);          // MAP # display
    if (part == 11u) return boxRect(944, 628, 148, 56);          // NEXT >
    if (part == 12u) return boxRect(1108, 628, 304, 56);         // RE-SOLVE VRAM
    // 13..15: Render feature toggles
    if (part == 13u) return boxRect(508, 728, 290, 56);          // STENCIL SHADOWS
    if (part == 14u) return boxRect(814, 728, 290, 56);          // AMBIENT OCCLUSION
    if (part == 15u) return boxRect(1120, 728, 292, 56);         // BEAT LIGHTS
    // 16: Top-right MENU pill when menu is closed
    return boxRect(1720, 28, 172, 52);
}

/// Handles menu open/close, hover state, and button clicks inside `play()`. Returns true when menu owns input.
bool handleMenu(inout Player p)
{
    Screen s = view[0];
    WorldBuffer w = vramWorld;

    if (keyboard.pressed(KeyCode.M))
    {
        w.menuOpen = w.menuOpen != 0u ? 0u : 1u;
        if (w.menuOpen != 0u)
            hold.release();
    }
    if (keyboard.pressed(KeyCode.Escape))
    {
        if (cursor.captured)
        {
            hold.release();
            w.menuOpen = 1u;
        }
        else
            w.menuOpen = w.menuOpen != 0u ? 0u : 1u;
    }

    bool open = showMenu != 0 || w.menuOpen != 0u;
    if (!open)
    {
        w.hoveredBtn = s.over(menuRect(16u)) ? 16u : 0u;
        if (s.clicked(menuRect(16u)))
        {
            w.menuOpen = 1u;
            hold.release();
        }
        vramWorld = w;
        return false;
    }

    // Track hovered button (1..15).
    uint hov = 0u;
    for (uint k = 1u; k <= 15u; k++)
        if (k != 10u && s.over(menuRect(k)))
            hov = k;
    w.hoveredBtn = hov;

    // Handle clicks.
    if (s.clicked(menuRect(1u)))
    {
        w.menuOpen = 0u;
        hold.take();
    }
    for (uint bi = 0u; bi < Biomes; bi++)
    {
        if (s.clicked(menuRect(2u + bi)))
        {
            uint startB = uint(clamp(startBiome, 0, 6));
            p.biomeTurns = (bi + Biomes - startB) % Biomes;
        }
    }
    if (s.clicked(menuRect(9u)) && p.maps > 0u)
        p.maps -= 1u;
    if (s.clicked(menuRect(11u)))
        p.maps += 1u;
    if (s.clicked(menuRect(12u)))
    {
        w.solveGen += 1u;
        w.forceSolve = 1u;
    }
    if (s.clicked(menuRect(13u)))
        w.shadowsOff = w.shadowsOff != 0u ? 0u : 1u;
    if (s.clicked(menuRect(14u)))
        w.aoOff = w.aoOff != 0u ? 0u : 1u;
    if (s.clicked(menuRect(15u)))
        w.beatLightsOff = w.beatLightsOff != 0u ? 0u : 1u;

    vramWorld = w;
    return true;
}

float3 biomeAccent(uint bi)
{
    if (bi == Hall)   return float3(0.55, 0.62, 0.92);
    if (bi == Snow)   return float3(0.55, 0.82, 1.0);
    if (bi == Desert) return float3(0.95, 0.56, 0.24);
    if (bi == Lava)   return float3(1.0, 0.32, 0.08);
    if (bi == Meadow) return float3(0.32, 0.82, 0.28);
    if (bi == City)   return float3(0.86, 0.54, 0.22);   // industrial sodium-amber
    return float3(0.44, 0.72, 0.22);                     // sewer toxic olive
}

[Draw(shade: menuLook, blend: mix, copies: MenuParts)]
ItemVertex menuDraw(ItemVertex v)
{
    bool open = isMenuOpen();
    if ((!open && copy != 16u) || (open && copy == 16u))
    {
        v.position = float2(-100);
        v.depth = -2500;
        return v;
    }
    Rect r = menuRect(copy);
    v = view[0].quad(v, r);
    v.depth = copy == 0u ? -2100.0 : -2200.0;
    return v;
}

float4 menuLook(ItemInput i)
{
    Rect r = menuRect(copy);
    float2 p = i.local - r.size * 0.5;
    colour c = colours.transparent;
    WorldBuffer w = vramWorld;
    bool hov = w.hoveredBtn == copy;

    // 16: Top-right MENU pill when menu is closed
    if (copy == 16u)
    {
        let pill = Box(r.size, 12).measured(p);
        c.paint(pill.filled(1.2), hov ? colour(0.14, 0.17, 0.24, 0.88) : colour(0.04, 0.05, 0.08, 0.72));
        c.paint(pill.stroked(1.5, 1.2), hov ? colours.gold : colour(1, 1, 1, 0.22));
        c.paint(Label(text("M  MENU"), 22).filled(p), hov ? colours.gold : colours.white);
        return c;
    }

    // 0: Main glass panel + header + live VRAM buffer diagnostics
    if (copy == 0u)
    {
        let panel = Box(r.size, 22).measured(p);
        c.paint(panel.filled(1.5), colour(0.03, 0.036, 0.05, 0.92));
        c.paint(panel.stroked(2.0, 1.5), colour(0.65, 0.52, 0.34, 0.45));

        c.paint(Label(text("XANADU ARENA"), 40).moved(float2(0, -322)).filled(p), colours.white);

        // Live VRAM World Buffer & Solver readout (each Text <= 20 chars)
        uint kb = max(w.vramBytes / 1024u, 1u);
        c.paint(Label(text("VRAM KB ").appended(kb), 17).moved(float2(-355, -274)).filled(p), colour(0.45, 0.90, 0.68, 0.92));
        c.paint(Label(text("BOXES ").appended(w.activeBoxes), 17).moved(float2(-175, -274)).filled(p), colour(0.45, 0.90, 0.68, 0.92));
        c.paint(Label(text("ARCH ").appended(w.activeArch), 17).moved(float2(0, -274)).filled(p), colour(0.45, 0.90, 0.68, 0.92));
        c.paint(Label(text("REACH ").appended(w.reachableLedges), 17).moved(float2(170, -274)).filled(p), colour(0.45, 0.90, 0.68, 0.92));
        c.paint(Label(text("SOLVED ").appended(w.resolvedOverlaps), 17).moved(float2(345, -274)).filled(p), colour(0.45, 0.90, 0.68, 0.92));

        // Section headings
        c.paint(Label(text("BIOME"), 16).moved(float2(-420, -152)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("MAP & GPU SOLVER"), 16).moved(float2(-372, 64)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("RENDERING"), 16).moved(float2(-400, 166)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("ESC / M MENU"), 16).moved(float2(-250, 344)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("WASD MOVE"), 16).moved(float2(-30, 344)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("SPACE JUMP  LMB FIRE"), 16).moved(float2(215, 344)).filled(p), colour(1, 1, 1, 0.45));
        return c;
    }

    // 1: PLAY / RESUME primary button
    if (copy == 1u)
    {
        let btn = Box(r.size, 14).measured(p);
        c.paint(btn.filled(1.2), hov ? colour(0.98, 0.78, 0.28, 0.96) : colour(0.88, 0.66, 0.18, 0.92));
        c.paint(Label(player.engaged != 0u ? text("RESUME ARENA") : text("ENTER ARENA"), 26).filled(p), colour(0.05, 0.05, 0.07, 1.0));
        return c;
    }

    // 2..8: 7 Biome selector cards
    if (copy >= 2u && copy <= 8u)
    {
        uint bi = copy - 2u;
        bool active = biomeNow() == bi;
        float3 acc = biomeAccent(bi);
        let card = Box(r.size, 12).measured(p);
        c.paint(card.filled(1.2), active ? colour(acc.r * 0.28, acc.g * 0.28, acc.b * 0.28, 0.92)
            : hov ? colour(0.13, 0.16, 0.22, 0.88) : colour(0.07, 0.085, 0.12, 0.85));
        c.paint(card.stroked(active ? 2.5 : 1.5, 1.2), active ? colour(acc, 1.0) : colour(1, 1, 1, hov ? 0.45 : 0.16));
        let bar = Box(float2(8, r.size.y - 18), 4).moved(float2(-r.size.x * 0.5 + 14, 0)).measured(p);
        c.paint(bar.filled(1.0), colour(acc, active ? 1.0 : 0.7));
        c.paint(Label(biomeName(bi), 23).moved(float2(6, 0)).filled(p), active ? colours.white : colour(0.86, 0.88, 0.94, 0.88));
        return c;
    }

    // 9..12: Seed & Solver controls
    let btn = Box(r.size, 10).measured(p);
    if (copy == 10u)
    {
        c.paint(btn.filled(1.2), colour(0.05, 0.06, 0.09, 0.85));
        c.paint(btn.stroked(1.2, 1.2), colour(1, 1, 1, 0.15));
        c.paint(Label(text("MAP #").appended(mapSeed()), 22).filled(p), colours.gold);
        return c;
    }
    if (copy == 9u || copy == 11u || copy == 12u)
    {
        bool isSolve = copy == 12u;
        c.paint(btn.filled(1.2), isSolve
            ? (hov ? colour(0.14, 0.42, 0.36, 0.95) : colour(0.08, 0.28, 0.24, 0.90))
            : (hov ? colour(0.16, 0.20, 0.28, 0.92) : colour(0.08, 0.10, 0.15, 0.86)));
        c.paint(btn.stroked(1.5, 1.2), isSolve ? colour(0.32, 0.95, 0.78, 0.75) : colour(1, 1, 1, hov ? 0.45 : 0.18));
        Text lbl = copy == 9u ? text("< PREV") : copy == 11u ? text("NEXT >") : text("RE-SOLVE VRAM");
        c.paint(Label(lbl, 20).filled(p), isSolve ? colour(0.75, 1.0, 0.92, 1.0) : colours.white);
        return c;
    }

    // 13..15: Feature toggles
    bool on = copy == 13u ? effectiveShadows() : copy == 14u ? effectiveAo() > 0.0 : effectiveBeatLights() > 0.0;
    c.paint(btn.filled(1.2), on ? colour(0.14, 0.20, 0.24, 0.90) : colour(0.07, 0.075, 0.10, 0.82));
    c.paint(btn.stroked(1.5, 1.2), on ? colour(0.68, 0.78, 0.42, 0.8) : colour(1, 1, 1, hov ? 0.4 : 0.15));
    Text tLbl = copy == 13u ? (on ? text("SHADOWS: ON") : text("SHADOWS: OFF"))
        : copy == 14u ? (on ? text("AO: ON") : text("AO: OFF"))
        : (on ? text("BEAT LIGHTS: ON") : text("BEAT LIGHTS: OFF"));
    c.paint(Label(tLbl, 19).filled(p), on ? colours.white : colour(1, 1, 1, 0.48));
    return c;
}
