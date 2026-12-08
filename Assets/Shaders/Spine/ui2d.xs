module ui2d;

public component Ui2D {
    float4 rect;
    float4 colour;
    float cornerRadius;
    uint parentId;
    uint flags;
}

public component UiClickEvent {
    uint entityId;
    uint button;
}

public tag UiHovered;
public tag UiPressed;

inbox float4 uiPointer[8];
outbox UiClickEvent uiClicks[64];

system ui2d_layout
    each entity e (inout Ui2D u)
{
    // Clamp non-negative extents in-place
    u.rect.zw = max(u.rect.zw, float2(1.0, 1.0));
}

system ui2d_panel_look
    each fragment px of entity e (in Ui2D u)
{
    float2 halfSize = u.rect.zw * 0.5;
    float2 p = abs(px.local - halfSize) - (halfSize - float2(u.cornerRadius, u.cornerRadius));
    float d = length(max(p, float2(0.0, 0.0))) + min(max(p.x, p.y), 0.0) - u.cornerRadius;
    float alpha = saturate(0.5 - d);
    merge float4(u.colour.rgb, u.colour.a * alpha) into e.target with blend mix;
}
