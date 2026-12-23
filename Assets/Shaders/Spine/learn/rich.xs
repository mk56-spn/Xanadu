module learn.rich;
using engine.rich.rich as rich;

// Rich text: styles, wrapping and alignment, shaping, characters from the engine's other fonts, and links.

string Title = "[center][size=64][b][gradient=#ffd36b to=#ff7ab8]Rich text[/gradient][/b][/size]\n[color=#8a93b8]drawn from real font outlines[/color][/center]";
string Styles = "[b]bold[/b], [i]italic[/i], [u]underline[/u], [s]strike[/s], [color=#7fd8ff]colour[/color], [size=48]big[/size] and [size=20]small[/size], x[sup]2[/sup] + H[sub]2[/sub]O.\n[weight=200]Thin[/weight] [weight=900]Black[/weight] [outline=#d0246a width=0.08]outline[/outline] [shadow=#000 x=4 y=5]shadow[/shadow] [glow=#4cf]glow[/glow] [bg=#2a3560] background [/bg]";
string Shaping = "Kerning and ligatures: AVATAR, Wo, To, fi fl ffi. Marks: naïve café, Ångström, Zoë.\nΕλληνικά, Русский, Tiếng Việt.\n[font=code]if (a[lb]i[rb] >= 0) { b = a -> c; } // code[/font]";
string Symbols = "♔♕♖♗♘♙ ♠♥♦♣ ★☆ ✓✗ → ⇒ ↔ ∑∏√∞ ⚠ ⚡ ☂ ⌘ ⌨\n😀 😺 🚀 🐉 🌍 🎲 🍎 ❤️ ✨ 🔥";
string Wrapped = "[justify]A paragraph wraps at the width of its box, breaking after spaces and hyphens, and a justified line stretches its spaces until both edges are straight. The last line stays where its alignment puts it.[/justify]\n[right]Right aligned[/right]\n[indent=40][*] A bullet hangs in the indent, and its wrapped lines line up under the first one of the item.\n[*] Another item.[/indent]";
string Links = "Choose: [link=1]the lighthouse[/link], [link=2]the cave[/link] or [link=3]the sea[/link].";

prefab Sky { FillsTarget; DrawOrder(0); }
prefab Card { DrawRect; DrawOrder(1); }
prefab Words : rich.RichText { DrawOrder(2); }
prefab LongWords : rich.LongRichText { DrawOrder(2); }

singleton Background : Sky { }
singleton Answer : Words { }
singleton Choice { uint link; }

sound Typed = "Assets/Audio/Ui/textentry-type.flac";

void Start()
{
    addCard(float4(60, 40, 1800, 170));
    addCard(float4(60, 230, 880, 300));
    addCard(float4(60, 550, 880, 270));
    addCard(float4(60, 840, 880, 190));
    addCard(float4(980, 230, 880, 560));
    addCard(float4(980, 810, 880, 220));
    addLongWords(rich.longMarkup(Title, TitleLength), 32, float4(60, 56, 1800, 150));
    addLongWords(rich.longMarkup(Styles, StylesLength), 34, float4(90, 252, 820, 260));
    addLongWords(rich.longMarkup(Shaping, ShapingLength), 30, float4(90, 570, 820, 240));
    addLongWords(rich.longMarkup(Symbols, SymbolsLength), 38, float4(90, 860, 820, 160));
    addLongWords(rich.longMarkup(Wrapped, WrappedLength), 30, float4(1010, 250, 820, 520));
    addWords(rich.markup(Links, LinksLength), 34, float4(1010, 840, 820, 170));
    Answer.RichStyle.size = 34;
    Answer.DrawRect.rect = float4(1010, 930, 820, 60);
}

void addCard(float4 rect) { cmd.Spawn(Card, DrawRect(rect)); }

void addWords(rich.Markup words, float size, float4 rect)
{
    cmd.Spawn(Words, words, rich.RichStyle(size: size, colour: float4(0.93, 0.94, 1, 1)), DrawRect(rect));
}

void addLongWords(rich.LongMarkup words, float size, float4 rect)
{
    cmd.Spawn(LongWords, words, rich.RichStyle(size: size, colour: float4(0.93, 0.94, 1, 1)), DrawRect(rect));
}

void Frame()
{
    rich.Update();
    PickChoice();
    AnswerChoice();
}

void PickChoice(rich.LinkClicked clicked) { Choice.link = clicked.link; }

/// The clicked link's answer, typed out.
void AnswerChoice()
{
    if (Choice.link == 0) return;
    Answer.RichStyle.charsPerSecond = 30;
    Answer.RichStyle.typeSound = Typed;
    rich.setMarkup(Answer, "[color=gold]You chose number [/color]");
    rich.addNumber(Answer.Markup, Choice.link);
    Choice.link = 0;
    rich.addText(Answer.Markup, ", as written: [link]");
}

colour SkyLook(Background, Pixel px) { return float4(lerp(float3(0.03, 0.04, 0.09), float3(0.07, 0.05, 0.12), px.uv.y), 1); }

colour CardLook(Card, in DrawRect r, Pixel px)
{
    float2 q = abs(px.local) - (r.rect.zw * 0.5 - 14);
    float d = length(max(q, 0)) - 14;
    return float4(0.11, 0.13, 0.2, saturate(0.5 - d));
}
