// The menu (M or Escape, or the MENU pill): set the hour, travel to a place, turn shadows and AO on or off.

/// Open the menu at the start (1) or not (0).
[Default(0)] uniform int showMenu;

struct MenuState
{
    uint open;
    uint hovered;
    uint shadowsOff;
    uint aoOff;
};

Stored<MenuState> menuState;

static const uint MenuCard = 0, MenuResume = 1, MenuHours = 2, MenuPlaces = 6, MenuShadows = 14, MenuAo = 15, MenuPill = 16;
static const uint MenuParts = 17;

bool isMenuOpen() => showMenu != 0 || menuState.open != 0u;

Rect boxRect(float x, float y, float w, float h) => Rect(x, y, x + w, y + h);

Rect menuRect(uint part)
{
    if (part == MenuCard) return boxRect(460, 130, 1000, 820);
    if (part == MenuResume) return boxRect(620, 240, 680, 60);
    if (part >= MenuHours && part < MenuPlaces) return boxRect(508 + float(part - MenuHours) * 230, 376, 212, 60);
    if (part >= MenuPlaces && part < MenuShadows)
    {
        uint k = part - MenuPlaces;
        return boxRect(508 + float(k % 4) * 230, 516 + float(k / 4) * 76, 212, 60);
    }
    if (part == MenuShadows) return boxRect(508, 740, 442, 60);
    if (part == MenuAo) return boxRect(970, 740, 442, 60);
    return boxRect(1720, 28, 172, 52);
}

float menuHour(uint k) => float4(6, 12.5, 18.6, 23)[k];
Text hourName(uint k) => k == 0 ? text("DAWN") : k == 1 ? text("NOON") : k == 2 ? text("DUSK") : text("NIGHT");

/// The places the menu travels to, by their number (Sites stands for the falls).
uint menuPlace(uint k) => uint[8](Town, Castle, VillageA, VillageB, Tower, Sites, Stones, Lodge)[k];

/// Stands you back from place `k` looking at it (Sites: below the great falls).
void travel(inout Player p, uint k)
{
    float2 at, look;
    if (k >= Sites)
    {
        at = float2(FallX + 520, riverZ(FallX + 520) + 260);
        look = float2(FallX, riverZ(FallX));
    }
    else
    {
        Place s = sites[k];
        float2 back = normalize(sites[Town].at - s.at + float2(0.1, 0.3));
        at = k == Town ? s.at + float2(-120, -160) : s.at + back * (s.radius + 260);
        look = k == Town ? sites[Castle].at : s.at;
    }
    p.at = float3(at.x, min(groundY(at), -surfaceAt(at)) - 2, at.y);
    p.velocity = float3(0);
    float2 to = look - at;
    p.yaw = atan2(to.x, to.y);
    p.pitch = -0.05;
}

bool handleMenu(inout Player p)
{
    Screen s = view[0];
    MenuState w = menuState;
    if (keyboard.pressed(KeyCode.M))
    {
        w.open = w.open != 0u ? 0u : 1u;
        if (w.open != 0u)
            hold.release();
    }
    if (keyboard.pressed(KeyCode.Escape))
    {
        if (cursor.captured)
        {
            hold.release();
            w.open = 1u;
        }
        else
            w.open = w.open != 0u ? 0u : 1u;
    }
    bool open = showMenu != 0 || w.open != 0u;
    if (!open)
    {
        w.hovered = s.over(menuRect(MenuPill)) ? MenuPill : 0u;
        if (s.clicked(menuRect(MenuPill)))
        {
            w.open = 1u;
            hold.release();
        }
        menuState = w;
        return false;
    }
    uint hov = 0u;
    for (uint k = 1u; k < MenuPill; k++)
        if (s.over(menuRect(k)))
            hov = k;
    w.hovered = hov;
    if (s.clicked(menuRect(MenuResume)))
    {
        w.open = 0u;
        hold.take();
    }
    for (uint k = 0; k < 4; k++)
        if (s.clicked(menuRect(MenuHours + k)))
            p.clock += fmod(menuHour(k) - hourNow() + 48, 24);
    for (uint k = 0; k < 8; k++)
        if (s.clicked(menuRect(MenuPlaces + k)))
            travel(p, menuPlace(k));
    if (s.clicked(menuRect(MenuShadows)))
        w.shadowsOff = w.shadowsOff != 0u ? 0u : 1u;
    if (s.clicked(menuRect(MenuAo)))
        w.aoOff = w.aoOff != 0u ? 0u : 1u;
    menuState = w;
    return true;
}

[Draw(shade: menuLook, blend: mix, copies: MenuParts)]
ItemVertex menuDraw(ItemVertex v)
{
    bool open = isMenuOpen();
    if ((!open && copy != MenuPill) || (open && copy == MenuPill))
    {
        v.position = float2(-100);
        v.depth = -2500;
        return v;
    }
    v = view[0].quad(v, menuRect(copy));
    v.depth = copy == MenuCard ? -2100.0 : -2200.0;
    return v;
}

Text menuPlaceName(uint k) => menuPlace(k) >= Sites ? text("THE FALLS") : placeName(menuPlace(k));

float4 menuLook(ItemInput i)
{
    Rect r = menuRect(copy);
    float2 p = i.local - r.size * 0.5;
    colour c = colours.transparent;
    MenuState w = menuState;
    bool hov = w.hovered == copy;
    let box = Box(r.size, copy == MenuCard ? 22 : 12).measured(p);
    if (copy == MenuPill)
    {
        c.paint(box.filled(1.2), hov ? colour(0.14, 0.15, 0.17, 0.88) : colour(0.04, 0.045, 0.05, 0.62));
        c.paint(Label(text("M  MENU"), 22).filled(p), hov ? colours.gold : colours.white);
        return c;
    }
    if (copy == MenuCard)
    {
        c.paint(box.filled(1.5), colour(0.035, 0.038, 0.04, 0.92));
        c.paint(box.stroked(2.0, 1.5), colour(0.62, 0.55, 0.4, 0.45));
        c.paint(Label(text("THE VALLEY"), 40).moved(float2(-0, -340)).filled(p), colours.white);
        c.paint(Label(text("TIME OF DAY"), 16).moved(float2(-388, -140)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("TRAVEL"), 16).moved(float2(-420, -2)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("RENDERING"), 16).moved(float2(-400, 222)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("WASD SHIFT SPACE"), 16).moved(float2(-200, 368)).filled(p), colour(1, 1, 1, 0.45));
        c.paint(Label(text("T RUNS THE CLOCK"), 16).moved(float2(180, 368)).filled(p), colour(1, 1, 1, 0.45));
        return c;
    }
    if (copy == MenuResume)
    {
        c.paint(box.filled(1.2), hov ? colour(0.95, 0.78, 0.36, 0.96) : colour(0.84, 0.66, 0.26, 0.92));
        c.paint(Label(player.engaged != 0u ? text("RESUME") : text("ENTER THE VALLEY"), 26).filled(p), colour(0.05, 0.05, 0.06, 1.0));
        return c;
    }
    bool on = copy == MenuShadows ? effectiveShadows() : copy == MenuAo ? effectiveAo() > 0 : false;
    bool toggle = copy == MenuShadows || copy == MenuAo;
    c.paint(box.filled(1.2), on ? colour(0.16, 0.2, 0.22, 0.92) : hov ? colour(0.14, 0.15, 0.17, 0.9) : colour(0.07, 0.075, 0.08, 0.86));
    c.paint(box.stroked(1.5, 1.2), on ? colour(0.7, 0.75, 0.5, 0.8) : colour(1, 1, 1, hov ? 0.45 : 0.16));
    Text label = copy < MenuPlaces ? hourName(copy - MenuHours)
        : copy < MenuShadows ? menuPlaceName(copy - MenuPlaces)
        : copy == MenuShadows ? (on ? text("SHADOWS: ON") : text("SHADOWS: OFF"))
        : (on ? text("AO: ON") : text("AO: OFF"));
    c.paint(Label(label, 20).filled(p), toggle && !on ? colour(1, 1, 1, 0.5) : colours.white);
    return c;
}
