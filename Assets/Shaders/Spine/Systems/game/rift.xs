module game.rift;
use look;

// The entrance's rift, round its middle: everything near it the drawer sets numbers for each frame, in item units
// (made screen pixels with `unit`) unless a pixel width is said. Charging or dormant: a soft glow, motes spiralling in,
// a ring imploding on the beat, the seam (two lenses), four pips counting the beats in and an arrow the way a dash exit
// goes. Released (release.y = 1): a bloom, two shockwaves, sparks flying out and the seam flung wide then snapping
// shut. The flare up and down the field is game.rift_flare.
public component Rift {
    /// Half the body's width, the seam's half height.
    float2 size = float2(30, 120);
    /// The glow's radii and alpha.
    float3 glow = float3(75, 156, 0.18);
    /// The seam: the outer lens's half width, the inner's, their alphas.
    float4 lens = float4(5, 2.4, 0.35, 0.85);
    /// The imploding ring: radius, width (pixels), alpha.
    float3 ring = float3(0, 2, 0);
    /// The motes: their phase (song ms over one trip), how far out they start, their alpha scale, shown (0 or 1).
    float4 motes = float4(0, 312, 0.35, 0);
    /// The pips: beats left to the release, shown (0 or 1), the pip spacing and radius.
    float4 pips = float4(4, 0, 22, 6);
    /// The dash exit's arrow: its way (x, y), its alpha, shown (0 or 1).
    float4 exit = float4(0, 0, 0, 0);
    /// The release: how far through it (0..1), released (0 or 1).
    float2 release = float2(0, 0);
    /// The rift's colour: the entrance's blue, a teleporter's red. Motes, seam and bloom are it washed towards white.
    float4 hue = float4(0.4, 0.65, 1, 1);
}

public const int RiftMotes = 18;
public const int RiftSparks = 12;
