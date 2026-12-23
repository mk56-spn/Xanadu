module mockups.glass;
using ui.ui2d as ui;
using ui.theme;
using mockups.kit as kit;
using mockups.game as game;

// Frosted glass over the game. The game is drawn a second time, small, and blurred across and then down; a pane shows the part
// of that which is behind it, tinted with the theme's surface.
//
// What shows through is dimmed so that a pane never gets brighter than Brightest, however bright the game is there. White glass is
// the other way round: it never gets darker than Dimmest. The theme's text colours are chosen against that, so words on a pane
// stay readable over anything.

/// The game, then blurred across, then blurred both ways: a quarter of the screen's size.
pool Surface glassGame[1] { format: rgba16f, size: (480, 270), life: one_frame };
pool Surface glassAcross[1] { format: rgba16f, size: (480, 270), life: one_frame, after: glassGame };
pool Surface glassBlurred[1] { format: rgba16f, size: (480, 270), life: one_frame, after: glassAcross };

const float Spread = 7;             // the blur's standard deviation, in pixels of the small picture
const float Brightest = 0.036;      // the most light a pane gives off, 0..1 linear: the faintest text has 4.5 to 1 against it
const float Dimmest = 0.60;         // the least light white glass gives off

/// Whether the panes are of white glass, for dark words.
public singleton Glass { uint white; }

public tag Pass;
component Seen { float2 offset; }
Target gameTarget() { Target t = {}; t.target = glassGame.claim(); return t; }
Target acrossTarget() { Target t = {}; t.target = glassAcross.claim(); return t; }
Target blurredTarget() { Target t = {}; t.target = glassBlurred.claim(); return t; }
tag Across;
tag Down;
prefab GamePass { Pass; Seen; FillsTarget; DrawOrder(0); gameTarget(); }
prefab AcrossPass { Pass; Across; FillsTarget; DrawOrder(0); acrossTarget(); }
prefab DownPass { Pass; Down; FillsTarget; DrawOrder(0); blurredTarget(); }

/// Makes the blurred picture of the game, moved by `shift` as addGame's is. The panes need it.
public void addBackdrop(float2 shift)
{
    cmd.Spawn(GamePass, Seen(shift));
    cmd.Spawn(AcrossPass);
    cmd.Spawn(DownPass);
}

[Opaque]
colour GamePassLook(in Seen s, GamePass, Pixel px)
{
    return float4(saturate(game.scene((px.screenUv - 0.5) * float2(1920, 1080) - s.offset, 4)), 1);
}

float3 blurred(Entity surface, float2 uv, float2 way)
{
    float3 sum = float3(0, 0, 0);
    float total = 0;
    for (int i = -16; i <= 16; i++) {
        float weight = exp(-0.5 * float(i * i) / (Spread * Spread));
        sum += weight * sampleSurface(surface, clamp(uv + way * float(i), 0.002, 0.998)).rgb;
        total += weight;
    }
    return sum / total;
}

[Opaque]
colour AcrossLook(Across, Pixel px) { return float4(blurred(glassGame.claim(), px.screenUv, float2(1.0 / 480, 0)), 1); }
[Opaque]
colour DownLook(Down, Pixel px) { return float4(blurred(glassAcross.claim(), px.screenUv, float2(0, 1.0 / 270)), 1); }

/// A pane of frosted glass. `through` is how much of the game's light reaches it (0..1).
component Pane { float through; }
prefab PaneColumn : ui.Column { ui.CustomDraw; Pane; ui.Shadow(28, 8, 0.38); }

public Entity pane(Entity parent, float2 size, float2 padding, float gap, float radius, float through)
{
    return cmd.SpawnChild(parent, PaneColumn, Pane(through), ui.Stack(ui.Vertical, gap, ui.Stretch), ui.Box(size, half2(padding)), ui.Style(ThemeNone, ThemeText, radius));
}

float grain(float2 p) { return frac(sin(dot(floor(p), float2(12.9898, 78.233))) * 43758.5453) - 0.5; }

colour PaneLook(in Pane pane, in ui.Box b, in ui.Style s, in ui.Shadow shadow, PaneColumn, Pixel px)
{
    float2 size = b.rect.zw, p = px.local;
    float inside = ui.boxCoverage(p, size, s.cornerRadius);
    float4 under = ui.shadowColour(shadow, p, size, s.cornerRadius);
    if (inside <= 0) return under;
    float3 behind = sampleSurface(glassBlurred.claim(), px.screenUv).rgb;
    // Some of the game's own colour, some of it only as warm light.
    float3 warm = dot(behind, float3(0.30, 0.55, 0.15)) * float3(1.16, 0.96, 0.78);
    float3 c = 0.74 * Theme.colours[ThemeSurface].rgb + pane.through * lerp(behind, warm, 0.35);
    if (Glass.white != 0) {
        // The game's colour is made stronger, as white takes most of it away.
        float3 vivid = saturate(lerp(dot(behind, float3(0.30, 0.55, 0.15)) * float3(1, 1, 1), behind, 1.7));
        float3 mixed = pow(lerp(Theme.colours[ThemeSurface].rgb, vivid, saturate(1.5 * pane.through)), float3(2.2, 2.2, 2.2));
        float3 least = Dimmest * float3(1.05, 0.99, 0.92);
        c = pow(least + (1 - least) * mixed, float3(1 / 2.2, 1 / 2.2, 1 / 2.2));
        c += grain(px.local) * 0.004;
        float edge = inside - ui.boxCoverage(p, size - 2, max(s.cornerRadius - 1, 0));
        return ui.over(float4(lerp(c, float3(1, 1, 1), 0.6 * edge), inside), under);
    }
    float light = dot(pow(c, float3(2.2, 2.2, 2.2)), float3(0.2126, 0.7152, 0.0722));
    c *= pow(Brightest * (1 - exp(-light / Brightest)) / max(light, 1e-4), 1 / 2.2);
    c += grain(px.local) * 0.004;
    // The glass is brighter along its edge, most at the top.
    float rim = inside - ui.boxCoverage(p, size - 2, max(s.cornerRadius - 1, 0));
    c += rim * float3(1, 0.86, 0.66) * lerp(0.20, 0.07, saturate(0.5 + p.y / size.y));
    return ui.over(float4(c, inside), under);
}
