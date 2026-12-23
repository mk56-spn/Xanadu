module manual.words;
using engine.text as text;

// A line of text that changes.

prefab Title : text.TextLine
{
    text.makeText("Ready", 48, text.TextCentre);
    DrawRect(float4(0, 110, 380, 64));
    DrawOrder(1);
}

void Start() { cmd.Spawn(Title); }

void CountDown(ref text.Text t, Title)
{
    uint left = 3 - uint(time) % 4;
    text.textClear(t);
    if (left == 0) text.textAdd(t, "Go");
    else text.textAdd(t, left);
}

void Frame()
{
    CountDown();
    text.Layout();
}
