module ui.icons;
using ui.ui2d as ui;
using ui.theme;

// Line icons, drawn on a grid 24 units wide at any size, with one stroke width so that they look like one set.
//
//     cmd.SpawnChild(row, icons.IconView, icons.Icon(icons.Search));
//
// An icon is a widget of its own beside its words, in a Row.

public enum Shape : uint {
    Folder, File, Search, Play, Pause, StepForward, StepBack, Restart, Layers, Cube, Gauge, Clock, Terminal, Table, Sliders, Code, Graph,
    Save, Undo, Picture, Book, Contrast, Plus, ChevronRight, ChevronDown, Close, Dots, Expand, Warning, Check, Columns, Diamond, Eye, Wave, Lock,
    Record, Skip, Chip, Target, Menu, SkipBack,
    ArrowUp, ArrowDown, ArrowOut, Duplicate, Trash, Column, Row, Grid, Scroll, Card, Spacer, Divider, Tabs, Dialog,
    Letter, Heading, Button, Checkbox, Radio, Switch, Slider, Progress, Field, Number, Dropdown, Star, Heart, Home, User, Gear
}

/// `shape` is one of Shape's values, `size` the icon's side in pixels, `colour` a Theme… index and `stroke` a line's width in pixels.
public component Icon { Shape shape; float size = 16; uint colour = ThemeTextDim; float stroke = 1.5; }

public prefab IconView : ui.Widget { ui.CustomDraw; Icon; ui.Box(float2(16, 16)); }

/// Adds an icon to a row or any other widget.
public Entity addIcon(Entity parent, Shape shape, float size = 16, uint colour = ThemeTextDim, float stroke = 1.5)
{
    return cmd.SpawnChild(parent, IconView, Icon(shape, size, colour, stroke), ui.Box(float2(size, size)));
}

float line(float2 p, float ax, float ay, float bx, float by)
{
    float2 a = float2(ax, ay), edge = float2(bx, by) - a, w = p - a;
    return length(w - edge * saturate(dot(w, edge) / dot(edge, edge)));
}

float circle(float2 p, float x, float y, float r) { return abs(length(p - float2(x, y)) - r); }
float disc(float2 p, float x, float y, float r) { return length(p - float2(x, y)) - r; }

/// Distance to a rounded box, negative inside.
float solidBox(float2 p, float x, float y, float halfWidth, float halfHeight, float r)
{
    float2 out = abs(p - float2(x, y)) - float2(halfWidth, halfHeight) + r;
    return length(max(out, 0)) + min(max(out.x, out.y), 0) - r;
}

float box(float2 p, float x, float y, float halfWidth, float halfHeight, float r) { return abs(solidBox(p, x, y, halfWidth, halfHeight, r)); }

float min3(float a, float b, float c) { return min(a, min(b, c)); }
float min4(float a, float b, float c, float d) { return min(min(a, b), min(c, d)); }

/// Distance to a triangle that points right, with its tip at x = `tip`.
float rightTriangle(float2 p, float back, float tip, float halfHeight)
{
    return min3(line(p, back, -halfHeight, back, halfHeight), line(p, back, -halfHeight, tip, 0), line(p, back, halfHeight, tip, 0));
}

/// Distance to an arc round (x, y) without its part to the upper right.
float openCircle(float2 p, float x, float y, float r)
{
    float2 d = p - float2(x, y);
    if (d.x > 0 && d.y < 0 && d.x > -d.y * 0.2) return min(length(d - float2(r, 0)), length(d - float2(0.196, -0.98) * r));
    return abs(length(d) - r);
}

/// Distance to an icon's strokes at `p`, in units from the middle of its 24 by 24 grid, y down.
float strokeDistance(Shape shape, float2 p)
{
    switch (shape) {
        case Shape.Folder: return min4(line(p, -9, 7, -9, -7), min(line(p, -9, -7, -3, -7), line(p, -3, -7, -1, -4)), min(line(p, -1, -4, 9, -4), line(p, 9, -4, 9, 7)), line(p, 9, 7, -9, 7));
        case Shape.File: return min4(min(line(p, -7, -9, -7, 9), line(p, -7, 9, 7, 9)), line(p, 7, 9, 7, -4), min(line(p, 7, -4, 2, -9), line(p, 2, -9, -7, -9)), min(line(p, 2, -9, 2, -4), line(p, 2, -4, 7, -4)));
        case Shape.Search: return min(circle(p, -1.5, -1.5, 6.5), line(p, 3.2, 3.2, 8.5, 8.5));
        case Shape.Play: return rightTriangle(p, -5.5, 8, 8);
        case Shape.Pause: return min(line(p, -4, -7, -4, 7), line(p, 4, -7, 4, 7));
        case Shape.StepForward: return min(rightTriangle(p, -7, 4, 6.5), line(p, 7.5, -6.5, 7.5, 6.5));
        case Shape.StepBack: return min(rightTriangle(float2(-p.x, p.y), -7, 4, 6.5), line(p, -7.5, -6.5, -7.5, 6.5));
        case Shape.Restart: return min3(openCircle(p, 0, 0, 7.5), line(p, 1.5, -7.4, -2, -10.5), line(p, 1.5, -7.4, -2, -4.3));
        case Shape.Layers: return min4(min(line(p, 0, -9, 9, -4), line(p, 0, -9, -9, -4)), min(line(p, 0, 1, 9, -4), line(p, 0, 1, -9, -4)), min(line(p, -9, 0.5, 0, 5.5), line(p, 9, 0.5, 0, 5.5)), min(line(p, -9, 5, 0, 10), line(p, 9, 5, 0, 10)));
        case Shape.Cube: return min4(min3(line(p, 0, -9.5, 8, -5), line(p, 0, -9.5, -8, -5), line(p, 0, -0.5, 0, 9.5)), min(line(p, 0, -0.5, 8, -5), line(p, 0, -0.5, -8, -5)), min(line(p, 8, -5, 8, 5), line(p, -8, -5, -8, 5)), min(line(p, 8, 5, 0, 9.5), line(p, -8, 5, 0, 9.5)));
        case Shape.Gauge: {
            float2 d = p - float2(0, 3);
            float arc = d.y > 4 ? min(length(d - float2(8.06, 4)), length(d - float2(-8.06, 4))) : abs(length(d) - 9);
            return min(arc, line(p, 0, 3, 4, -2.5));
        }
        case Shape.Clock: return min3(circle(p, 0, 0, 9), line(p, 0, -5, 0, 0), line(p, 0, 0, 3.5, 2));
        case Shape.Terminal: return min3(box(p, 0, 0, 9.5, 8, 2), min(line(p, -5, -3, -1.5, 0), line(p, -5, 3, -1.5, 0)), line(p, 1.5, 3.5, 5.5, 3.5));
        case Shape.Table: return min3(box(p, 0, 0, 9, 8, 2), line(p, -9, -2.7, 9, -2.7), min(line(p, -9, 2.7, 9, 2.7), line(p, -2.5, -2.7, -2.5, 8)));
        case Shape.Sliders: return min3(min3(line(p, -9, -5, 0.5, -5), line(p, 6.5, -5, 9, -5), circle(p, 3.5, -5, 3)), min3(line(p, -9, 5, -6.5, 5), line(p, -0.5, 5, 9, 5), circle(p, -3.5, 5, 3)), 1e3);
        case Shape.Code: return min(min(line(p, -4.5, -6, -10, 0), line(p, -10, 0, -4.5, 6)), min(line(p, 4.5, -6, 10, 0), line(p, 10, 0, 4.5, 6)));
        case Shape.Graph: return min3(min3(circle(p, -6.5, 0, 3), circle(p, 6.5, -6, 3), circle(p, 6.5, 6, 3)), line(p, -3.8, -1.3, 3.8, -4.8), line(p, -3.8, 1.3, 3.8, 4.8));
        case Shape.Save: return min3(min(line(p, 0, -9, 0, 3.5), line(p, 0, 3.5, -5, -1.5)), line(p, 0, 3.5, 5, -1.5), min3(line(p, -9, 3.5, -9, 8.5), line(p, -9, 8.5, 9, 8.5), line(p, 9, 8.5, 9, 3.5)));
        case Shape.Undo: {
            float2 d = p - float2(2.5, 2.5);
            float turn = d.x > 0 ? abs(length(d) - 5.5) : 1e3;
            return min4(turn, line(p, -8, -3, 2.5, -3), line(p, -3, 8, 2.5, 8), min(line(p, -8, -3, -3.5, -7.5), line(p, -8, -3, -3.5, 1.5)));
        }
        case Shape.Picture: return min4(box(p, 0, 0, 9.5, 8, 2), circle(p, -4, -2.8, 1.8), min(line(p, -9, 5.5, -3.5, 1.5), line(p, -3.5, 1.5, 0, 4.5)), min(line(p, 0, 4.5, 4.5, -0.5), line(p, 4.5, -0.5, 9.3, 4)));
        case Shape.Book: return min3(line(p, 0, -6, 0, 8.5), min4(line(p, 0, -6, -4, -8), line(p, -4, -8, -9.5, -8), line(p, -9.5, -8, -9.5, 6.5), line(p, -9.5, 6.5, 0, 8.5)), min4(line(p, 0, -6, 4, -8), line(p, 4, -8, 9.5, -8), line(p, 9.5, -8, 9.5, 6.5), line(p, 9.5, 6.5, 0, 8.5)));
        case Shape.Contrast: return min(circle(p, 0, 0, 9), max(disc(p, 0, 0, 8.5), -p.x));
        case Shape.Plus: return min(line(p, -7, 0, 7, 0), line(p, 0, -7, 0, 7));
        case Shape.ChevronRight: return min(line(p, -3, -6, 3, 0), line(p, 3, 0, -3, 6));
        case Shape.ChevronDown: return min(line(p, -6, -3, 0, 3), line(p, 0, 3, 6, -3));
        case Shape.Close: return min(line(p, -6, -6, 6, 6), line(p, -6, 6, 6, -6));
        case Shape.Dots: return min3(disc(p, -7, 0, 0.9), disc(p, 0, 0, 0.9), disc(p, 7, 0, 0.9));
        case Shape.Expand: return min4(min(line(p, -8, -3, -8, -8), line(p, -8, -8, -3, -8)), min(line(p, 8, -3, 8, -8), line(p, 8, -8, 3, -8)), min(line(p, -8, 3, -8, 8), line(p, -8, 8, -3, 8)), min(line(p, 8, 3, 8, 8), line(p, 8, 8, 3, 8)));
        case Shape.Warning: return min4(line(p, 0, -8.5, 9.5, 8), line(p, 9.5, 8, -9.5, 8), line(p, -9.5, 8, 0, -8.5), min(line(p, 0, -2.5, 0, 2), disc(p, 0, 5, 0.4)));
        case Shape.Check: return min(line(p, -7.5, 0.5, -2.5, 5.5), line(p, -2.5, 5.5, 7.5, -5.5));
        case Shape.Columns: return min(box(p, 0, 0, 9.5, 8, 2), line(p, 0, -8, 0, 8));
        case Shape.Diamond: return min4(line(p, 0, -8, 8, 0), line(p, 8, 0, 0, 8), line(p, 0, 8, -8, 0), line(p, -8, 0, 0, -8));
        case Shape.Eye: return min(max(abs(length(p - float2(0, 6 * -sign(p.y))) - 11.5), 0), circle(p, 0, 0, 2.8));
        case Shape.Wave: return min4(line(p, -9, -1.5, -9, 1.5), line(p, -4.5, -5, -4.5, 5), min(line(p, 0, -9, 0, 9), line(p, 4.5, -4, 4.5, 4)), line(p, 9, -1.5, 9, 1.5));
        case Shape.Lock: return min3(box(p, 0, 3.5, 7, 5.5, 2), p.y < -4.5 ? abs(length(p - float2(0, -4.5)) - 4) : 1e3, min(line(p, -4, -4.5, -4, -2), line(p, 4, -4.5, 4, -2)));
        case Shape.Record: return min(circle(p, 0, 0, 9), disc(p, 0, 0, 3.5));
        case Shape.Skip: return min(min(line(p, -8, -6.5, -1.5, 0), line(p, -1.5, 0, -8, 6.5)), min(line(p, 0.5, -6.5, 7, 0), line(p, 7, 0, 0.5, 6.5)));
        case Shape.Chip: return min4(box(p, 0, 0, 6.5, 6.5, 1.5), box(p, 0, 0, 2.2, 2.2, 0.5), min(line(float2(p.x, abs(p.y)), -3, 6.5, -3, 9.5), line(float2(p.x, abs(p.y)), 3, 6.5, 3, 9.5)), min(line(float2(abs(p.x), p.y), 6.5, -3, 9.5, -3), line(float2(abs(p.x), p.y), 6.5, 3, 9.5, 3)));
        case Shape.Target: return min3(circle(p, 0, 0, 6.5), line(float2(abs(p.x), p.y), 6.5, 0, 10, 0), line(float2(p.x, abs(p.y)), 0, 6.5, 0, 10));
        case Shape.SkipBack: return min(min(line(p, 8, -6.5, 1.5, 0), line(p, 1.5, 0, 8, 6.5)), min(line(p, -0.5, -6.5, -7, 0), line(p, -7, 0, -0.5, 6.5)));
        case Shape.ArrowUp: return min3(line(p, 0, -8, 0, 8), line(p, 0, -8, -6, -2), line(p, 0, -8, 6, -2));
        case Shape.ArrowDown: return min3(line(p, 0, -8, 0, 8), line(p, 0, 8, -6, 2), line(p, 0, 8, 6, 2));
        case Shape.ArrowOut: return min4(line(p, -8, 8, -8, -1), line(p, -8, -1, 8, -1), line(p, 8, -1, 2, -7), line(p, 8, -1, 2, 5));
        case Shape.Duplicate: return min3(box(p, 3, 3, 6, 6, 2), min(line(p, -9, -7, -9, 4), line(p, -7, -9, 4, -9)), length(p - float2(-8.6, -8.6)) - 0.4);
        case Shape.Trash: return min4(line(p, -8, -5.5, 8, -5.5), min(line(p, -6, -5.5, -5, 9), line(p, 6, -5.5, 5, 9)), line(p, -5, 9, 5, 9), min3(line(p, -3, -5.5, -3, -9), line(p, -3, -9, 3, -9), line(p, 3, -9, 3, -5.5)));
        case Shape.Column: return min3(box(p, 0, -6.2, 9, 2.6, 1), box(p, 0, 0.6, 9, 2.6, 1), box(p, 0, 7.4, 9, 2.6, 1));
        case Shape.Row: return min3(box(p, -6.8, 0, 2.6, 9, 1), box(p, 0, 0, 2.6, 9, 1), box(p, 6.8, 0, 2.6, 9, 1));
        case Shape.Grid: return box(abs(p), 5, 5, 3.6, 3.6, 1);
        case Shape.Scroll: return min4(box(p, 0, 0, 9, 9, 2), line(p, 5.5, -5.5, 5.5, 0), line(p, -5.5, -4, 1, -4), min(line(p, -5.5, 0, 1, 0), line(p, -5.5, 4, 1, 4)));
        case Shape.Card: return min(box(p, 0, 0, 9, 9, 3), min(line(p, -5, -4, 5, -4), line(p, -5, 0.5, 1, 0.5)));
        case Shape.Spacer: return min4(line(p, -9.5, -6, -9.5, 6), line(p, 9.5, -6, 9.5, 6), line(p, -6, 0, 6, 0), min(line(float2(abs(p.x), abs(p.y)), 6, 0, 3, 3), 1e3));
        case Shape.Divider: return min3(line(p, -9.5, 0, 9.5, 0), line(p, -5, -6, 5, -6), line(p, -5, 6, 5, 6));
        case Shape.Tabs: return min3(box(p, 0, 2.5, 9.5, 6.5, 1), box(p, -5.2, -6.5, 4.3, 2.5, 1), line(p, 2, -7, 9, -7));
        case Shape.Dialog: return min4(box(p, 0, 0, 9.5, 8, 2), line(p, -5.5, -3.5, 5.5, -3.5), line(p, -5.5, 0, 2, 0), box(p, 4.5, 4.2, 2.2, 1, 0.5));
        case Shape.Letter: return min3(line(p, -7, -8, 7, -8), line(p, 0, -8, 0, 8), line(p, -2.5, 8, 2.5, 8));
        case Shape.Heading: return min3(line(p, -6.5, -8, -6.5, 8), line(p, 6.5, -8, 6.5, 8), line(p, -6.5, 0, 6.5, 0));
        case Shape.Button: return min(box(p, 0, 0, 10, 5.5, 3), line(p, -4, 0, 4, 0));
        case Shape.Checkbox: return min3(box(p, 0, 0, 8, 8, 2), line(p, -4, 0.3, -1.2, 3.2), line(p, -1.2, 3.2, 4.2, -3));
        case Shape.Radio: return min(circle(p, 0, 0, 8.5), disc(p, 0, 0, 3));
        case Shape.Switch: return min(box(p, 0, 0, 10, 5.5, 5.5), disc(p, 4.5, 0, 2.4));
        case Shape.Slider: return min3(line(p, -10, 0, -1.5, 0), line(p, 7.5, 0, 10, 0), circle(p, 3, 0, 3.8));
        case Shape.Progress: return min(box(p, 0, 0, 10, 3.5, 3.5), solidBox(p, -4, 0, 3.6, 0.9, 0.9));
        case Shape.Field: return min(box(p, 0, 0, 10, 6, 1.5), line(p, -6, -2.5, -6, 2.5));
        case Shape.Number: return min4(line(p, -2, -8, -4, 8), line(p, 4, -8, 2, 8), line(p, -7.5, -3, 8, -3), line(p, -8, 3, 7.5, 3));
        case Shape.Dropdown: return min3(box(p, 0, 0, 10, 6, 1.5), line(p, 2, -1.2, 4.5, 1.3), line(p, 4.5, 1.3, 7, -1.2));
        case Shape.Star: {
            float turn = atan2(p.x, -p.y), near = abs(fmod(turn + 21.99115, 1.256637) - 0.6283185);
            float2 q = length(p) * float2(sin(0.6283185 - near), cos(0.6283185 - near));
            return line(q, 0, 10, 2.4, 3.3);
        }
        case Shape.Heart: {
            float2 q = float2(abs(p.x), p.y);
            return min(q.y < -2.5 || q.x > 8.4 ? abs(length(q - float2(4.6, -3)) - 4.6) : 1e3, line(q, 8.7, -0.8, 0, 8.5));
        }
        case Shape.Home: return min4(line(p, -9.5, 0, 0, -8.5), line(p, 0, -8.5, 9.5, 0), min(line(p, -6.5, -2.5, -6.5, 8.5), line(p, 6.5, -2.5, 6.5, 8.5)), line(p, -6.5, 8.5, 6.5, 8.5));
        case Shape.User: return min(circle(p, 0, -4, 4.2), p.y < 8.6 ? abs(length(p - float2(0, 10)) - 8.5) : 1e3);
        case Shape.Gear: {
            float turn = atan2(p.y, p.x), near = fmod(turn + 6.6758844, 0.7853982) - 0.3926991;
            float2 q = length(p) * float2(cos(near), sin(near));
            return min3(circle(p, 0, 0, 3), circle(p, 0, 0, 6.8), line(q, 6.8, 0, 9.8, 0));
        }
        case Shape.Menu: return min3(line(p, -8, -5.5, 8, -5.5), line(p, -8, 0, 8, 0), line(p, -8, 5.5, 8, 5.5));
    }
    return 1e3;
}

colour IconLook(in Icon icon, IconView, Pixel px)
{
    float scale = icon.size / 24;
    float4 c = Theme.colours[icon.colour];
    c.a *= saturate(0.5 + 0.5 * icon.stroke - strokeDistance(icon.shape, px.local / scale) * scale);
    return c;
}
