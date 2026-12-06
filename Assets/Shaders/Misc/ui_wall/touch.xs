// Using the controls, every frame after the hit test (hit.xs): press the row the aim is on and it answers.
//
//   meters    are sliders: hold and drag along one
//   toggles   flip
//   buttons   count their presses
//   swatches  step to the next colour and stop cycling
//
// With the mouse free you press where the pointer is; with it taken (walking), the dot in the middle aims, and while
// a slider is held the mouse moves the dot along it instead of turning the view. A press on nothing with the mouse free
// takes the mouse, as clicking the view always did.

/// The control being held: which row, what kind, where its pointer is in the view's units (the dot follows it).
struct Grab
{
    uint row;
    Kind kind;
    float2 pixel;
    uint active;
};

resource Grab grab;
/// Each row's value once touched, plus one (0: never touched, so it shows its own).
list float controlValues[MostNodes];

float valueOr(uint r, float untouched) => controlValues[r] > 0 ? controlValues[r] - 1 : untouched;
bool touched(uint r) => controlValues[r] > 0;
void setValue(uint r, float v) { controlValues[r] = v + 1; }

/// Whether a slider is held: the mouse moves it, not the view (walk.xs).
bool sliding() => grab.active != 0 && grab.kind == Kind.Meter;
/// Whether row `r` is the control being held.
bool held(uint r) => grab.active != 0 && grab.row == r;

/// How full a meter is: as it was dragged to, or a slow swing of its own.
float meterFull(uint r, Shows v) => valueOr(r, 0.5 + 0.45 * sin(time * 1.3 + float(v.tower * 31 + v.level) * 0.37));
/// Whether a toggle is on: as it was flipped, or every other one.
bool toggleOn(uint r, Shows v) => valueOr(r, (v.tower + v.level) % 2 == 0 ? 1 : 0) > 0.5;

/// The held slider, at where the aim crosses its plane.
void slide(uint r)
{
    float t;
    float2 p = crossing(aim[0], r, t);
    if (!(t > 0))
        return;
    Rectangle box = laidBoxes[r];
    float x = pointedAt(worlds[r].world(), p, box.size()).local.x - box.min.x;
    setValue(r, saturate(x / max(box.size().x, 1)));
}

/// One thread: a press grabs the control under the aim and does what it does; a slider follows while held.
system touch after hitNearest once
{
    Grab g = grab;
    Screen s = view[0];
    bool pressed = cursor.captured ? cursor.pressed(buttons.left) : s.grabbed(Rect(float2(0), s.size));
    if (g.active == 0 && pressed)
    {
        uint r = pickedRow();
        Kind kind = r == ~0u ? Kind.Root : shows[r].kind;
        if (kind == Kind.Meter || kind == Kind.Toggle || kind == Kind.Button || kind == Kind.Swatch)
        {
            g.active = 1;
            g.row = r;
            g.kind = kind;
            g.pixel = aim[0].pixel;
            if (kind == Kind.Toggle)
                setValue(r, toggleOn(r, shows[r]) ? 0 : 1);
            else if (kind == Kind.Button)
                setValue(r, valueOr(r, 0) + 1);
            else if (kind == Kind.Swatch)
                setValue(r, frac(valueOr(r, 0) + 0.125));
        }
        else if (!cursor.captured)
            hold.take();
    }
    if (g.active != 0 && !cursor.held(buttons.left))
        g.active = 0;
    grab = g;
    if (g.active != 0 && g.kind == Kind.Meter)
        slide(g.row);
}
