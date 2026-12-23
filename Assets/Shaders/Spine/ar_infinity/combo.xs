module ar_infinity.combo;
using ar_infinity.draw as draw;
using ar_infinity.map as map;
using ui.gloss as gloss;
using engine.text as text;

// The combo so far, in the bottom left corner, after osu!lazer's Argon counter: segmented digits over the outlines of all their segments,
// which swell at each hit. In the Aero skin it is a card like the menu's, with round digits. Autoplay misses nothing, so the combo is how many of `times` the song has passed.
//
// A world fills `times`, says how many in Combo.many, calls MakeLabel once and Update after draw.DrawMap and before ui.Layout. All of it follows from the song's
// time alone, so it is right after a skip and stands still in a pause.

/// When each thing that counts was hit: circles, spinners, and sliders' heads, ticks, turns and ends, in order.
public pool Buffer times { type: float, rows: MostTimes };
public const uint MostTimes = 65536;

public singleton Combo { bool on = true; uint many; }
singleton Now { uint combo; float size = 1; }

const float2 Place = float2(50, 880);                                       // of 1920x1080: the label's corner
const float LabelHeight = 34, DigitWide = 46, DigitHigh = 78, Step = 57;
const float Stroke = 11;                                                    // a segment's width
const float Margin = 26;                                                    // around the digits, for the shade behind them
const float SwellTime = 0.5;
const uint Swells = 12;                                                     // how many hits back still show in the size

singleton Digits { DrawRect; DrawOrder(2); }
singleton Label : text.TextLine { }

public void MakeLabel()
{
    Label.Text.face = text.SansBold;
    text.textAdd(Label.Text, "COMBO");
}

uint digitsOf(uint n) { uint many = 1; while (n > 9) { n /= 10; many++; } return many; }

public void Update()
{
    Digits.DrawRect.rect = 0;
    Label.DrawRect.rect = 0;
    if (!Combo.on || !draw.Song.playing || Combo.many == 0) return;

    float time = draw.Song.time;
    uint low = 0, high = Combo.many;
    while (low < high) { uint mid = (low + high) / 2; if (times[mid] > time) high = mid; else low = mid + 1; }
    Now.combo = low;

    // Each hit makes it a tenth bigger than it was, and it goes back to its size until the next.
    float size = 1;
    for (uint n = low > Swells ? low - Swells : 0; n < low; n++) {
        size = min(size * 1.1, 1.4);
        float left = saturate(1 - ((n + 1 < low ? times[n + 1] : time) - times[n]) / SwellTime);
        size = 1 + (size - 1) * left * left * left * left * left;
    }
    Now.size = size;

    float scale = screenSize.x / 1920;
    Label.DrawOrder.order = 3;
    Label.Text.size = 22 * scale;
    Label.Text.colour = map.Map.skin == map.Aero ? float4(1, 1, 1, 1) : float4(0.6, 0.867, 1, 1);
    Label.DrawRect.rect = float4(Place * scale, 200 * scale, text.textHeight(22 * scale));
    float2 whole = float2(Step * (digitsOf(low) + 1), DigitHigh) * 1.4 + 2 * Margin + float2(0, LabelHeight);
    Digits.DrawRect.rect = float4(Place - Margin, whole) * scale;
}

/// The segments of 0 to 9: top, upper right, lower right, bottom, lower left, upper left and middle, a bit each.
uint segmentsOf(uint digit)
{
    const uint lit[10] = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };
    return lit[digit];
}
/// The signed distance to a segment along x, `half_` from its middle to a tip.
float toSegment(float2 p, float half_) { p = abs(p); return max(p.y - 0.5 * Stroke, (p.x + p.y - half_) * 0.7071); }

/// The signed distances to the nearest segment in `lit` (x) and to the nearest of all seven (y).
float2 toSegments(uint lit, float2 p)
{
    const float2 far = 0.5 * float2(DigitWide - Stroke, DigitHigh - Stroke);
    float wide = far.x - 1.2, high = 0.5 * far.y - 1.2;
    float2 near_ = 1e6;
    for (uint k = 0; k < 7; k++) {
        bool level = k == 0 || k == 3 || k == 6;
        float2 middle = level ? float2(0, k == 0 ? -far.y : k == 3 ? far.y : 0) : float2(k < 3 ? far.x : -far.x, (k == 1 || k == 5 ? -0.5 : 0.5) * far.y);
        float2 q = p - middle;
        float d = level ? toSegment(q, wide + 0.5 * Stroke - 1.2) : toSegment(q.yx, high + 0.5 * Stroke - 1.2);
        near_ = min(near_, float2((lit >> k & 1) != 0 ? d : 1e6, d));
    }
    return near_;
}

/// How much of a rounded box of `size` a pixel is in, `d` from its middle.
float boxCover(float2 d, float2 size, float corner)
{
    float2 q = abs(d) - 0.5 * size + corner;
    return saturate(0.5 - length(max(q, 0)) - min(max(q.x, q.y), 0) + corner);
}
const float BandHigh = 40, Corner = 12, RoundStep = 48, RoundSize = 28;

/// A white glass card under a blue band, `p` from the label's corner: the card is there whatever the digits do.
float4 cardLook(float2 p, uint many, float sharp)
{
    float2 size = float2(RoundStep * (many + 1) + 24, LabelHeight + DigitHigh + 22), d = p + float2(14, 8) - 0.5 * size;
    float v = d.y + 0.5 * size.y;
    float3 c = lerp(gloss.White, float3(0.80, 0.93, 0.99), saturate((v - BandHigh) / (size.y - BandHigh)));
    c = lerp(c, gloss.gel(gloss.Aqua, v / BandHigh), saturate(BandHigh - v));
    c = lerp(gloss.White, c, boxCover(d, size - 4, Corner - 2));

    float2 q = p - float2(2, LabelHeight + 9);
    // The digits swell about their middle.
    float2 middle = float2(0.5 * RoundStep * (many + 1), 0.5 * DigitHigh);
    q = (q - middle) / (1 + 0.35 * (Now.size - 1)) + middle;
    if (q.x > 0 && q.x < RoundStep * (many + 1) && abs(q.y - middle.y) < 0.5 * DigitHigh) {
        uint at = min(uint(q.x / RoundStep), many), n = Now.combo;
        float2 local = (q - float2((at + 0.5) * RoundStep, middle.y)) / RoundSize;
        for (uint k = at + 1; k < many; k++) n /= 10;
        float away;
        if (at < many) away = map.toDigit(n % 10, local);
        else { float2 a = abs(local - float2(0, 0.52)); away = a.x + a.y > 0.9 ? length(a - 0.45) : abs(a.x - a.y) * 0.7071; }
        float edge = RoundSize * sharp;
        c = lerp(c, gloss.Navy, saturate((0.255 - away) * edge + 0.5));
        c = lerp(c, gloss.gel(gloss.Aqua, saturate(0.5 + 0.42 * local.y)), saturate((0.165 - away) * edge + 0.5));
    }
    float card = boxCover(d, size, Corner), shade = 0.4 * smoothstep(8, -4, length(max(abs(d - float2(0, 3)) - 0.5 * size + Corner, 0)) - Corner);
    return float4(c * card + gloss.Navy * shade * (1 - card), card + shade * (1 - card));
}

[Blend(Premultiplied)]
colour DigitsLook(in DrawRect r, Digits, Pixel px)
{
    float scale = screenSize.x / 1920;
    uint many = digitsOf(Now.combo);
    float2 p = (px.local + 0.5 * r.rect.zw) / scale - Margin;
    if (map.Map.skin == map.Aero) return cardLook(p, many, scale);
    // A soft shade under the label and digits, so they read over the pile.
    float2 size = float2(Step * (many + 1) * Now.size, LabelHeight + DigitHigh * Now.size);
    float2 out = max(max(-p, p - size), 0);
    float shade = saturate(1 - length(out) / Margin), alpha = 0.6 * shade * shade * (3 - 2 * shade);

    p = (p - float2(0, LabelHeight)) / Now.size;
    float white = 0;
    if (p.x >= -2 && p.x < Step * (many + 1) && abs(p.y - 0.5 * DigitHigh) < 0.5 * DigitHigh + 2) {
        uint at = min(uint(max(p.x, 0) / Step), many), n = Now.combo;
        float2 q = p - float2(at * Step + 0.5 * DigitWide, 0.5 * DigitHigh);
        for (uint k = at + 1; k < many; k++) n /= 10;
        float2 near_ = toSegments(at < many ? segmentsOf(n % 10) : 0, q);
        if (at == many) {                         // the x after them
            float2 a = abs(q - float2(0, 0.25 * DigitHigh));
            near_.x = max(abs(a.x - a.y) * 0.7071 - 0.45 * Stroke, max(a.x, a.y) - 0.22 * DigitHigh);
        }
        float soft = Now.size * scale;
        white = max(saturate(0.5 - near_.x * soft), 0.25 * saturate(1.2 - abs(near_.y + 0.8) * soft));
    }
    return float4(white, white, white, max(alpha, white));
}
