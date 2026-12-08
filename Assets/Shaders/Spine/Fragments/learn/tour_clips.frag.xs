module learn.tour_clips.frag;
use learn.tour_clips;
import xanadu.art;

float4 tourClipsShade()
{
    Clip pop = clock.looped(2).clip(0.2, 0.6).eased(eases.outBack);
    Clip trip = clock.beats.looped(4).clip(0, 2).bounced();
    Keys<float2> path = Keys<float2>(float2(-180, 60))
        .to(0.5, float2(0, -90), eases.outQuad)
        .to(1, float2(180, 60), eases.inQuad);

    colour c = colours.transparent;
    c.paint(Circle(30 * pop.progress).moved(float2(0, 110)), colours.gold);
    c.paint(Circle(14).moved(path.at(trip)), colours.cyan);
    for (int k = 0; k < 4; k++)
    {
        Clip ring = clock.looped(2).clip(0, 0.5).staggered(k, 0.25).eased(eases.outQuad);
        c.paint(Circle(20 + 60 * ring.progress).hollowed(3).moved(float2(-210 + 140 * k, -110)), colours.pink.withAlpha(1 - ring.progress));
    }

    return c;
}

system tour_clips_look
    each fragment px of entity e (with TourClips)
{
    ItemInput i = itemInput(px);
    merge tourClipsShade() into e.target with blend mix;
}
