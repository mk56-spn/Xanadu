module ui.text_gradient;
use look;

// Tints white text along a line in the item's own space (from its middle, y down): startColour at `start` to
// endColour at `end`, clamped beyond either end. The text's own colour still gives the alpha, so fades keep working.
// Its look paints over the row's recorded text: Fragments/ui/text_gradient.frag.xs.
public component TextGradient {
    float4 startColour = float4(1.0, 1.0, 1.0, 1.0);
    float4 endColour = float4(1.0, 1.0, 1.0, 1.0);
    float2 start;
    float2 end = float2(1.0, 0.0);
}
