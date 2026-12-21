module learn.canvas;

// A single fragment shader with no magic screen: it puts the entity it draws on into the world.
// Canvas is a singleton wearing FillsTarget, so CanvasLook runs over its pixels every frame.

prefab Screen { FillsTarget; DrawOrder(0); }
singleton Canvas : Screen { }

colour CanvasLook(Canvas, Pixel px)
{
    return float4(px.uv, 0.5 + 0.5 * sin(time), 1);
}
