module learn.glow_badge;
use look;
import xanadu.colours;

// A glowing badge, built in six steps: each panel shows the picture as it was
// after that step (xanadu.steps). Read top to bottom; the numbered dots in a
// panel's corner say which step it stops at.
// Its look: Fragments/learn/glow_badge.frag.xs.
public component GlowBadge {
    float4 tint = colours.gold;
}
