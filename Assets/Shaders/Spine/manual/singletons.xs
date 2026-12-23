module manual.singletons;
using engine.text as text;

// One score, which any code reaches by its name.

singleton Score { uint points; float since; }

void Count()
{
    Score.since += dt;
    if (Score.since < 0.5) return;
    Score.points += 10;
    Score.since = 0;
}

void ShowScore(ref text.Text t, Label)
{
    text.textClear(t);
    text.textAdd(t, Score.points);
}

void Frame()
{
    Count();
    ShowScore();
    text.Layout();
}

// The rest sets the example up.

prefab Label : text.TextLine { text.makeText("", 72, text.TextCentre, text.SansLight); DrawRect(float4(0, 100, 380, 96)); DrawOrder(1); }
void Start() { cmd.Spawn(Label); }
