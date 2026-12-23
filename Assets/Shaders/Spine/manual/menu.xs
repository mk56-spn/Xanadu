module manual.menu;
using ui.ui2d as ui;
using engine.text as text;
using ui.theme;

// A column of buttons.

singleton Page : ui.Column
{
    ui.Grow(1);
    ui.Box(float2(0, 0), 40);
    ui.Stack(ui.Vertical, 10, 0.5);
}

singleton PlayButton : ui.Button
{
    ui.Box(float2(200, 40));
    ui.buttonText("Play");
}

singleton QuitButton : ui.Button
{
    ui.Box(float2(200, 40));
    ui.buttonText("Quit");
}

singleton Answer : ui.Label
{
    text.makeText("Press one", 16);
}

void Start()
{
    cmd.AddChild(Page, PlayButton);
    cmd.AddChild(Page, QuitButton);
    cmd.AddChild(Page, Answer);
}

void Press(PlayButton, ui.Clicked[] clicks)
{
    text.setText(Answer, "Off you go");
}

void Leave(QuitButton, ui.Clicked[] clicks)
{
    text.setText(Answer, "Not yet");
}

void Frame()
{
    ui.HandleInput();
    Press();
    Leave();
    ui.Layout();
}
