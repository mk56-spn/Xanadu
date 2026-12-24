module bench_widgets;
using ui.ui2d as ui;

// 40 columns of 30 buttons with words over the whole target, every one laid out and drawn each frame.
uniform float benchPad = 0;

prefab Back : ui.Row { ui.Grow(1); ui.Box(float2(0, 0), 4); ui.Stack(ui.Horizontal, 4); }
prefab Lane : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 2); }
prefab Cell : ui.Button { ui.Grow(1); ui.buttonText("Button"); }

void Start()
{
    Entity back = cmd.Spawn(Back);
    for (uint c = 0; c < 40; c++) {
        Entity lane = cmd.SpawnChild(back, Lane);
        for (uint r = 0; r < 30; r++) cmd.SpawnChild(lane, Cell);
    }
}

void Frame() { ui.HandleInput(); ui.Layout(); }
