module learn.reactive;
using ui.ui2d as ui;
using ui.words as words;
using engine.react as react;
using engine.rich.glyphs as glyphs;
using engine.input as input;

// Reactive UI proof (Docs/xslang/reactive-ui.md §8):
//   - Chamfered neon glass skin (non-rectangular)
//   - A posed panel with posed buttons inside it
//   - Rich text words inside buttons, whose letters ripple on hover and on the launch
//   - Live value driving pulse (music-like beat phase)
//   - Event chain: Play's click sends Launched -> Pulse reacts and sends Beacon -> Badge spins
//   - One custom motion (snappy), one custom letter effect (drift), one custom skin (ChamferSkin)
// No hand-written animation system anywhere in this file.

public component Glass { float glow; float tilt; float3 tint = float3(0.28, 0.72, 1.0); }

// About nobody, so every widget with an `on` for one hears it.
public event Launched { float power; }
public event Beacon { float power; }

/// Custom motion written right in this file: crisp overshoot ease, stable for any dt.
public void snappy(inout react.Drive d, float seconds)
{
    react.spring(d, seconds * 0.85, 0.35);
}

/// Custom letter effect written right in this file: gentle sideways sway and shimmer.
public void drift(inout glyphs.Letter l, float amount, float reach = 3.0)
{
    l.move.x += amount * reach * sin(time * 2.5 + float(l.index) * 0.7);
}

prefab Sky { FillsTarget; DrawOrder(0); }
singleton Background : Sky { }

prefab ChamferPanel : ui.Column { ui.CustomDraw; ui.Pose; Glass; }
prefab ChamferButton : ui.Button { ui.CustomDraw; ui.Pose; Glass; }

string TitleMarkup = "[center][size=44][b][drift][fire]REACTIVE[/fire][/drift][/b][/size]  [color=#8fd4ff]UI[/color][/center]";
string PlayMarkup = "[center][size=28][b][hot]LAUNCH[/hot][/b][/size][/center]";
string PulseMarkup = "[center][size=24][rainbow]CHAIN REACTION[/rainbow][/size][/center]";
string BadgeMarkup = "[center][size=20][color=#ffd36b]BEAT + BEACON[/color][/size][/center]";

scene ReactiveMenu {
    ChamferPanel Board {
        ui.Box(minSize: float2(640, 440), padding: 36);
        ui.Stack(direction: ui.Vertical, gap: 24, align: ui.Stretch, justify: 0.5);
        ui.Position(offset: float2(640, 320));
        ui.Pose(turn: -0.04, scale: 1.0);
        Glass(glow: 0.25, tint: float3(0.22, 0.65, 1.0));

        always {
            Glass.glow = 0.2 + 0.18 * pow(max(sin(time * 3.14159 * 2.0), 0.0), 6.0);
            Glass.tilt = (input.Pointer.position.x - 960.0) * 0.00025;
        }

        words.Words Title {
            words.markup(TitleMarkup, TitleMarkupLength);
            ui.Box(minSize: float2(0, 92), padding: float2(4, 24));
        }

        ChamferButton Play {
            ui.Box(minSize: float2(0, 74), padding: 12);
            ui.Pose(turn: 0.015, scale: 1.0);
            Glass(glow: 0.15, tint: float3(0.3, 0.9, 0.65));

            when (ui.hovered) {
                ui.Pose.scale = 1.07 : snappy(0.22);
                Glass.glow = 1.0 : react.ease(0.1);
            }
            when (ui.pressed) {
                ui.Pose.scale = 0.96 : react.ease(0.06);
            }
            on ui.Clicked {
                ui.Pose.turn += 0.18 : react.spring(0.5);
                flash Glass.glow = 2.5 : react.ease(0.4);
                cmd.Emit(Launched(3.0));
            }

            words.Words PlayWords {
                words.markup(PlayMarkup, PlayMarkupLength);

                when (ui.hovered(parentOf(self))) {
                    each letter in hot: lift(9) : react.spring(0.3), stagger(0.04);
                }
                on Launched {
                    flash each letter: burn : react.ease(0.7), stagger(0.05);
                }
            }
        }

        ChamferButton Pulse {
            ui.Box(minSize: float2(0, 64), padding: 10);
            ui.Pose(turn: -0.01, scale: 1.0);
            Glass(glow: 0.1, tint: float3(1.0, 0.45, 0.78));

            when (ui.hovered) {
                ui.Pose.scale = 1.05 : react.spring(0.25);
                Glass.glow = 0.9 : react.ease(0.12);
            }
            on Launched {
                flash Glass.glow = event.power : react.ease(0.5);
                flash ui.Pose.scale = 1.12 : snappy(0.3);
                cmd.Emit(Beacon(event.power * 0.9));
            }

            words.Words PulseWords {
                words.markup(PulseMarkup, PulseMarkupLength);

                on Launched {
                    flash each letter: lift(16) : react.spring(0.5, 0.5), stagger(0.03);
                }
            }
        }

        ChamferButton Badge {
            ui.Box(minSize: float2(0, 56), padding: 8);
            ui.Pose(scale: 1.0);
            Glass(glow: 0.08, tint: float3(1.0, 0.82, 0.3));

            always {
                ui.Pose.scale = 1.0 + 0.03 * pow(max(sin(time * 3.14159 * 2.0), 0.0), 8.0);
            }
            on Beacon {
                flash Glass.glow = event.power : react.ease(0.6);
                ui.Pose.turn += 6.2832 : react.spring(0.7);
            }

            words.Words BadgeWords {
                words.markup(BadgeMarkup, BadgeMarkupLength);
            }
        }
    }
}

void Start() { ReactiveMenu(); }

void Frame()
{
    ui.HandleInput();
    React();
    words.Layout();
    ui.Layout();
    words.Sync();
}

colour SkyLook(Background, Pixel px)
{
    float2 q = px.uv - 0.5;
    float glow = exp(-dot(q, q) * 4.5);
    return float4(lerp(float3(0.03, 0.04, 0.08), float3(0.08, 0.09, 0.18), glow), 1.0);
}

/// Non-rectangular chamfered glass skin shared by panel and buttons.
colour ChamferSkin(in ui.Box b, in Glass g, ui.CustomDraw, Pixel px)
{
    float2 half = b.rect.zw * 0.5;
    float cut = min(22.0, min(half.x, half.y) * 0.45);
    float2 p = abs(px.local);
    float boxD = max(p.x - half.x, p.y - half.y);
    float diag = (p.x + p.y - (half.x + half.y - cut)) * 0.70710678;
    float d = max(boxD, diag);
    float body = saturate(0.5 - d);
    float edge = saturate(1.0 - abs(d + 1.5) * 0.65);
    float sheen = saturate(0.5 + px.local.y / max(half.y, 1.0) * 0.3 + g.tilt);
    float3 fill = lerp(float3(0.07, 0.09, 0.14), g.tint * 0.25, sheen * (0.5 + 0.5 * g.glow));
    float3 rim = g.tint * (0.45 + 0.9 * g.glow);
    return float4(lerp(fill, rim, edge * 0.9), body * (0.86 + 0.12 * saturate(g.glow)));
}
