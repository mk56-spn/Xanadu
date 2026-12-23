module ar_infinity.hud;
using ar_infinity.draw as draw;
using ar_infinity.map as map;
using ar_infinity.combo as combo;
using engine.text as text;

// Top-right gameplay HUD matching osu!: the classic clockwise song-progress pie ("cheese") and the current accuracy readout.
// Autoplay hits every object with perfect timing, so accuracy stays at 100.00%.
//
// Call MakeLabel once in Start, and Update after draw.DrawMap and before ui.Layout.

const float Radius = 24;                                  // pie radius at 1080p
const float Border = 2.6;
const float Margin = 8;                                   // extra padding around the cheese disc for AA
const float2 CheeseCentre = float2(1862, 54);             // top-right corner at 1920x1080
const float AccSize = 36;
const float2 AccCorner = float2(1652, 30);                // neatly to the left of the cheese

public singleton Hud { bool on = true; }
singleton Now { float progress; }
singleton Cheese { DrawRect; DrawOrder(2); }
singleton AccLabel : text.TextLine { }

public void MakeLabel()
{
    AccLabel.Text.face = text.SansBold;
    text.textAdd(AccLabel.Text, "100.00%");
}

public void Update()
{
    Cheese.DrawRect.rect = 0;
    AccLabel.DrawRect.rect = 0;
    if (!Hud.on || !combo.Combo.on || !draw.Song.playing || map.Map.many == 0) return;

    float end = max(map.Map.lastEnd, 1);
    Now.progress = saturate(draw.Song.time / end);

    float scale = screenSize.x / 1920;
    float reach = (Radius + Margin) * scale;
    Cheese.DrawRect.rect = float4(CheeseCentre * scale - reach, reach * 2, reach * 2);

    AccLabel.DrawOrder.order = 3;
    AccLabel.Text.size = AccSize * scale;
    AccLabel.Text.colour = map.Map.skin == map.Cyber ? float4(0.84, 0.98, 1, 1)
        : map.Map.skin == map.WhiteCat ? float4(0.98, 0.94, 0.84, 1)
        : float4(1, 1, 1, 1);
    AccLabel.DrawRect.rect = float4(AccCorner * scale, 180 * scale, text.textHeight(AccSize * scale));
}

float3 fillColour()
{
    if (map.Map.skin == map.Cookiezi) return float3(0.56, 0.88, 1.0);
    if (map.Map.skin == map.WhiteCat) return float3(1.0, 0.84, 0.42);
    if (map.Map.skin == map.Cyber) return float3(0.18, 0.95, 1.0);
    if (map.Map.skin == map.Aero) return float3(0.85, 0.96, 1.0);
    return float3(1, 1, 1);
}

[Blend(Premultiplied)]
colour CheeseLook(Cheese, Pixel px)
{
    float scale = screenSize.x / 1920;
    float2 size = float2(Cheese.DrawRect.rect.z, Cheese.DrawRect.rect.w);
    float2 d = (px.uv - 0.5) * size / max(scale, 1e-4);
    float r = length(d);
    float outer = saturate(Radius + 0.5 - r);
    float inner = saturate(Radius - Border + 0.5 - r);
    if (outer <= 0.001) return 0;

    // Clockwise angle from 12 o'clock: 0 at top, 0.25 at right, 0.5 at bottom, 0.75 at left, 1 at top.
    float angle = atan2(d.x, -d.y);
    float turn = angle / 6.2831853 + (angle < 0 ? 1 : 0);
    float edge = (Now.progress - turn) * 6.2831853 * max(r, 1);
    float slice = Now.progress >= 0.9999 ? 1 : Now.progress <= 0.0001 ? 0 : saturate(edge + 0.5);

    float3 back = float3(0.02, 0.022, 0.03);
    float3 fill = fillColour();
    float3 rim = lerp(fill, float3(1, 1, 1), 0.5);

    // Subtle dark backing, filled progress wedge, and crisp outer ring.
    float4 disc = float4(back * 0.58, 0.58) * outer;
    float4 pie = float4(fill * (0.90 * inner * slice), 0.90 * inner * slice);
    float ringA = (outer - inner) * 0.92;
    float4 border = float4(rim * ringA, ringA);

    float4 c = pie + disc * (1 - pie.a);
    return border + c * (1 - border.a);
}
