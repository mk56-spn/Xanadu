module ui.ui2d_panel;
use ui.ui2d;

system ui2d_panel_look
    each fragment px of entity e (in Ui2D u)
{
    float2 halfSize = u.rect.zw * 0.5;
    float2 p = abs(px.local) - (halfSize - float2(u.cornerRadius, u.cornerRadius));
    float d = length(max(p, float2(0.0, 0.0))) + min(max(p.x, p.y), 0.0) - u.cornerRadius;
    float alpha = saturate(0.5 - d);
    merge float4(u.colour.rgb, u.colour.a * alpha) into e.target with blend mix;
}
