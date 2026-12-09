module ui.holo_panel;

public component HoloPanel {
    Entity surface;
    float scanlineAmt;
}

system holo_panel_look
    each fragment px of entity e (in HoloPanel h)
{
    float4 ui = sampleSurface(h.surface, px.uv);
    float scan = (1.0 - h.scanlineAmt) + h.scanlineAmt * (0.5 + 0.5 * sin(px.uv.y * 400.0 + time * 6.0));
    merge float4(ui.rgb * scan, ui.a) into e.target with blend premultiplied;
}
