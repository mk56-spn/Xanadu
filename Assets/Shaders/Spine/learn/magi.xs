module learn.magi;
using engine.text as text;
using learn.magi_draw as draw;
using ui.ui2d as ui;

// The MAGI's defence screen, written as a scene: what is on it and where, as a tree of values. The systems below move it,
// finding the parts they need by name. It is laid out for 1920 by 1080: look at it with the preview at 1080.

scene Magi
{
    draw.TrackField { draw.Plate(at: float2(960, 541), size: float2(1836, 872), scale: float2(1.046, 1.24)); draw.Tracks(438, 41, 97); }

    // Everything on the dial is stretched with it, so the three arms are one shape at three turns.
    draw.Group Dial {
        draw.Plate(at: float2(960, 535), scale: float2(1.046, 1.24));
        draw.RingDial { draw.Plate(at: float2(0, 6), size: float2(810, 810)); draw.Rings(148, 36, 8); }

        draw.Label { draw.Plate(at: float2(0, -24), size: float2(105, 24)); text.makeText("MAGI", 64); }
        draw.Label { draw.Plate(at: float2(0, 8), size: float2(37, 27)); text.makeText("01", 64); }
        draw.Label { draw.Plate(at: float2(0, 33), size: float2(48, 8)); text.makeText("ORIGINAL", 64); }

        draw.Group Balthasar {
            draw.Plate(turn: 0);
            draw.Shape { draw.Plate(at: float2(61.6, 23.4), size: float2(42, 140.3), slant: -0.577);
                draw.Label { draw.Plate(at: float2(0, 0), size: float2(138, 24), turn: -60); text.makeText("BALTHASAR-2", 64); } }
            draw.Shape { draw.Plate(at: float2(225, -29.2), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CELEBRUM", 64); } }
            draw.Shape { draw.Plate(at: float2(204.7, 5.9), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-3, 0), size: float2(163, 25)); text.makeText("CELEBELLUM", 64); } }
            draw.Shape { draw.Plate(at: float2(184.5, 41), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CALLOSUM", 64); } }
            draw.Shape { draw.Plate(at: float2(164.2, 76), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-4, 0), size: float2(153, 25)); text.makeText("OBLONGATE", 64); } }
        }

        draw.Group Melchior {
            draw.Plate(turn: -120);
            draw.Shape { draw.Plate(at: float2(61.6, 23.4), size: float2(42, 140.3), slant: -0.577);
                // Turned the other way round, or it would stand on its head.
                draw.Label { draw.Plate(at: float2(0, 0), size: float2(128, 24), turn: 120); text.makeText("MELCHIOR-1", 64); } }
            draw.Shape { draw.Plate(at: float2(225, -29.2), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CELEBRUM", 64); } }
            draw.Shape { draw.Plate(at: float2(204.7, 5.9), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-3, 0), size: float2(163, 25)); text.makeText("CELEBELLUM", 64); } }
            draw.Shape { draw.Plate(at: float2(184.5, 41), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CALLOSUM", 64); } }
            draw.Shape { draw.Plate(at: float2(164.2, 76), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-4, 0), size: float2(153, 25)); text.makeText("OBLONGATE", 64); } }
        }

        draw.Group Casper {
            draw.Plate(turn: 120);
            draw.Shape { draw.Plate(at: float2(61.6, 23.4), size: float2(42, 140.3), slant: -0.577);
                draw.Label { draw.Plate(at: float2(0, 0), size: float2(120, 24), turn: -60); text.makeText("CASPER-3", 64); } }
            draw.Shape { draw.Plate(at: float2(225, -29.2), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CELEBRUM", 64); } }
            draw.Shape { draw.Plate(at: float2(204.7, 5.9), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-3, 0), size: float2(163, 25)); text.makeText("CELEBELLUM", 64); } }
            draw.Shape { draw.Plate(at: float2(184.5, 41), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-13, 0), size: float2(135, 25)); text.makeText("CALLOSUM", 64); } }
            draw.Shape { draw.Plate(at: float2(164.2, 76), size: float2(224, 35.1), slant: -0.577);
                draw.Label { draw.Plate(at: float2(-4, 0), size: float2(153, 25)); text.makeText("OBLONGATE", 64); } }
        }
    }

    // The channels' plugs and lamps, left and right.
    draw.Shape { draw.Plate(at: float2(462, 505), size: float2(136, 34)); draw.Paint(float3(0.50, 0.52, 0.27), 5, 14); }
    draw.Shape { draw.Plate(at: float2(462, 578), size: float2(136, 34)); draw.Paint(float3(0.50, 0.52, 0.27), 5, 14); }
    draw.Shape { draw.Plate(at: float2(1458, 505), size: float2(136, 34)); draw.Paint(float3(0.50, 0.52, 0.27), 5, 14); }
    draw.Shape { draw.Plate(at: float2(1458, 578), size: float2(136, 34)); draw.Paint(float3(0.50, 0.52, 0.27), 5, 14); }
    draw.Shape { draw.Plate(at: float2(343, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }
    draw.Shape { draw.Plate(at: float2(385, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }
    draw.Shape { draw.Plate(at: float2(427, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }
    draw.Shape { draw.Plate(at: float2(1493, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }
    draw.Shape { draw.Plate(at: float2(1535, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }
    draw.Shape { draw.Plate(at: float2(1577, 541), size: float2(32, 9)); draw.Paint(float3(0.30, 0.90, 0.60), 0, 4); }

    // The panels, in two rows at the top and the bottom.
    ui.Column Panels {
        ui.Grow(1);
        ui.Box(float2(0, 0), 11);
        ui.Row {
            ui.Stack(ui.Horizontal, gap: 605, justify: 0.5);
            draw.Panel DefenceScreen {
                draw.PanelBar { }
                draw.Frame {
                    draw.Words { ui.Grow(1); text.makeText("DANANG TYPE-B DEFENSE SCREEN", 64); }
                    draw.PanelRule { }
                    ui.Row {
                        ui.Stack(ui.Horizontal, justify: 1);
                        draw.Words { ui.Box(float2(274, 24)); text.makeText("on MAGI-01 ORIGINAL", 64); }
                    }
                }
                draw.PanelBar { }
            }
            draw.Panel Remaining {
                draw.PanelBar { }
                draw.Frame {
                    draw.Words { ui.Box(float2(0, 30)); text.makeText("TIME REMAINING TO COLLAPSE", 64); }
                    draw.PanelRule { }
                    ui.Row {
                        ui.Grow(1);
                        ui.Stack(ui.Horizontal, 22, align: 1);
                        draw.Words CollapseTime { ui.Grow(1); ui.Box(float2(0, 63)); draw.Ink(float3(1, 0.55, 0.05), 2.4); text.makeText("223,231", 64); }
                        draw.Words { ui.Box(float2(82, 41)); text.makeText("sec.", 64); }
                    }
                }
                draw.PanelBar { }
            }
        }
        ui.Widget { ui.Grow(1); }
        ui.Row {
            ui.Stack(ui.Horizontal, gap: 605, justify: 0.5);
            draw.Panel Protect {
                draw.PanelBar { }
                draw.Frame {
                    draw.Words { ui.Grow(1); text.makeText("PROTECT NO. 666", 64); }
                    draw.PanelRule { }
                    ui.Row {
                        ui.Stack(ui.Horizontal, justify: 1);
                        draw.Words { ui.Box(float2(274, 24)); text.makeText("on MAGI-01 ORIGINAL", 64); }
                    }
                }
                draw.PanelBar { }
            }
            draw.Panel Raised {
                draw.PanelBar { }
                draw.Frame {
                    draw.Words { ui.Box(float2(0, 30)); text.makeText("TIME SINCE SCREEN RAISED", 64); }
                    draw.PanelRule { }
                    ui.Row {
                        ui.Grow(1);
                        ui.Stack(ui.Horizontal, 22, align: 1);
                        draw.Words RaisedTime { ui.Grow(1); ui.Box(float2(0, 63)); draw.Ink(float3(1, 0.55, 0.05), 2.4); text.makeText("000,007", 64); }
                        draw.Words { ui.Box(float2(82, 41)); text.makeText("sec.", 64); }
                    }
                }
                draw.PanelBar { }
            }
        }
    }
}

const uint CollapseAt = 223231, RaisedAt = 7;

void Start() { Magi(); }

void Frame()
{
    CountDown();
    CountUp();
    draw.PlaceParts();
}

void showSeconds(inout text.Text t, uint seconds)
{
    text.textClear(t);
    text.textAdd(t, seconds / 1000, 3);
    text.textAdd(t, ",");
    text.textAdd(t, seconds % 1000, 3);
}

void CountDown(ref text.Text t, CollapseTime) { showSeconds(t, CollapseAt - min(uint(time), CollapseAt)); }
void CountUp(ref text.Text t, RaisedTime) { showSeconds(t, RaisedAt + uint(time)); }
