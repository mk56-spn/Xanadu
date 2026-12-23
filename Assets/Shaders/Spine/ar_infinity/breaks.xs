module ar_infinity.breaks;
using ar_infinity.draw as draw;
using engine.text as text;
using ui.ui2d as ui;

// osu!'s breaks, the gaps a mapper left to rest in: the playfield goes dark, and in its middle a number counts the seconds left over a bar
// that closes in. A world fills `breaks` and calls Update after draw.DrawMap and before ui.Layout.
//
// All of it follows from the song's time alone, so it is right after a skip and stands still in a pause.

/// One gap, and 1 when the map wants osu!'s letterbox in it. In order of time; unused rows are 0.
public struct Break { float start; float end; float letterbox; }
public const uint MostBreaks = 128;
public pool Buffer breaks { type: Break, rows: 128 };

/// `dim` is the share of the playfield's light a break takes.
public singleton Breaks { bool on = true; float dim = 0.7; }

const float FadeTime = 0.325;            // seconds, as in osu!: in from a break's start, and out before its end
const float BarWidth = 576, BarHeight = 10, NumberSize = 52, NumberGap = 12;     // of 1920x1080

singleton Number : text.TextLine { }
singleton Bar { DrawRect; DrawOrder(2); }

public void Update()
{
    draw.Wanted.dim = 0;
    draw.Wanted.letterbox = 0;
    Number.DrawRect.rect = 0;
    Bar.DrawRect.rect = 0;
    float time = draw.Song.time;
    uint n = 0;
    while (n < MostBreaks && breaks[n].end > 0 && breaks[n].end <= time) n++;
    if (!Breaks.on || !draw.Song.playing || n == MostBreaks || breaks[n].end <= 0 || time < breaks[n].start) return;

    float since = time - breaks[n].start, left = breaks[n].end - time, whole = breaks[n].end - breaks[n].start;
    float shown = saturate(min(since, left) / FadeTime);
    draw.Wanted.dim = Breaks.dim * shown;
    draw.Wanted.letterbox = breaks[n].letterbox * shown;

    // The bar opens quickly and is closed as the picture starts to come back.
    float scale = screenSize.x / 1920;
    float2 middle = 0.5 * screenSize;
    float opened = 1 - pow(1 - saturate(since / FadeTime), 5), open = opened * saturate(1 - since / max(whole - FadeTime, 0.01));
    float2 size = float2(BarWidth * open, BarHeight) * scale;
    Bar.DrawRect.rect = float4(middle - 0.5 * size, size);

    Number.Text.size = NumberSize * scale;
    Number.Text.align = text.TextCentre;
    Number.Text.colour = float4(1, 1, 1, shown);
    Number.DrawOrder.order = 2;
    text.textClear(Number.Text);
    text.textAdd(Number.Text, uint(ceil(left)));
    float high = text.textHeight(Number.Text.size);
    Number.DrawRect.rect = float4(middle.x - 200 * scale, middle.y - (0.5 * BarHeight + NumberGap) * scale - high, 400 * scale, high);
}

colour BarLook(in DrawRect r, Bar, Pixel px)
{
    return float4(1, 1, 1, Number.Text.colour.a * ui.boxCoverage(px.local, r.rect.zw, 0.5 * min(r.rect.z, r.rect.w)));
}
