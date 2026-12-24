module ui.words;
using ui.ui2d as ui;
using ui.theme as theme;
using engine.rich.rich as rich;
using engine.rich.glyphs;

// Rich text as a widget (Docs/xslang/reactive-ui.md §7): `words.Words { words.markup("[b]PLAY[/b] now"); }`. It is no Control, so
// clicks reach the button it is in. Without a Stack around it, it fills its parent, and its text stands in the middle of
// that, to the side its first line is aligned to. ui2d doesn't know of it, so only programs that use it load the fonts.
//
//     void Frame() { ui.HandleInput(); React(); words.Layout(); ui.Layout(); words.Sync(); }

/// Breaks lines at `width` pixels; at 0 at the width the widget had last frame, so its height is a frame late.
/// Words without it stay on one line.
public component Wrap { float width; }

public prefab Words {
    ui.Box; ui.Style; ui.Content;
    rich.Markup; rich.RichStyle; rich.RichState; rich.RichPointer; RichPlain;
    DrawRect; DrawTurn; DrawOrder; DynamicMesh;
}

/// The text of a Words, with its tags. For a prefab, a scene or cmd.Spawn.
public rich.Markup markup(uint words[], uint length) { return rich.markup(words, length); }
public rich.Markup markup(Characters words) { return rich.markup(words); }

/// Lays the words out and says how much room they need. Call it before ui.Layout.
public void Layout() { PrepareWords(); rich.Update(); MeasureWords(); }

/// Puts the words where ui.Layout put their widgets. Call it after.
public void Sync() { PlaceWords(); }

[LastFrame] void PrepareWords(Entity e, in ui.Box b, in ui.Style style, ref rich.RichStyle text, ref rich.RichPointer pointer, ref DrawRect r, Words)
{
    if (style.textColour < theme.ThemeColours) text.colour = theme.Theme.colours[style.textColour];
    text.fits = !has<Wrap>(e);
    if (!text.fits) r.rect.z = max(get<Wrap>(e).width > 0 ? get<Wrap>(e).width : b.rect.z - 2 * b.padding.x, 1);
    pointer.over = ui.PointerState.top == e;
    pointer.at = ui.pointerFor(e);
}

void MeasureWords(Entity e, ref ui.Content content, in rich.RichState text, Words)
{
    content.size = float2(has<Wrap>(e) ? get<Wrap>(e).width : text.width, text.height);
}

void PlaceWords(Entity e, in ui.Box b, in rich.RichState text, ref DrawRect r, ref DynamicMesh mesh, Words)
{
    if (b.order == 0) { mesh.count = 0; return; }
    float width = !has<Wrap>(e) ? text.width : get<Wrap>(e).width > 0 ? get<Wrap>(e).width : b.rect.z - 2 * b.padding.x;
    float2 room = b.rect.zw - 2 * float2(b.padding), size = float2(width, text.height);
    float side = text.align == rich.RichCentre ? 0.5 : text.align == rich.RichRight ? 1 : 0;
    r.rect = float4(round(b.rect.xy + float2(b.padding) + max(room - size, 0) * float2(side, 0.5)), size);
    r.cut = b.clip;
}
