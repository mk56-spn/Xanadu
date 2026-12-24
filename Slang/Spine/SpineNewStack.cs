using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A new Spine stack: one module file that runs on its own (Docs/engine.md §2 step 7). Its singleton is one
/// entity over the screen; its look paints it. Named for the module, so a rename keeps it
/// reading true (<see cref="SpineMove"/>).
/// </summary>
public static class SpineNewStack
{
    /// <summary>The file for module <paramref name="module"/> (<c>learn.new_stack</c>).</summary>
    public static string Text(string module)
    {
        string name = module[(module.LastIndexOf('.') + 1)..];
        string tag = Pascal(name);
        return $$"""
            module {{module}};
            import xanadu.art;

            // A new stack. {{tag}} is one entity over the whole screen, and {{tag}}Look paints every pixel of it: change
            // the look and the game reruns as you type. Add components for what the game holds, a Frame() that lists the
            // systems it runs, and other modules with `using`.
            prefab Screen { FillsTarget; DrawOrder(0); }
            singleton {{tag}} : Screen { }

            colour {{tag}}Look({{tag}}, Pixel px)
            {
                colour sky = lerp(colours.midnightBlue, colours.darkSlateBlue, px.uv.y);
                let blob = Circle(120 + 20 * sin(time * 2));
                return lerp(sky, colours.gold, blob.filled((px.uv - 0.5) * screenSize, 2));
            }

            """;
    }

    /// <summary>The file for module <paramref name="module"/> as a UI screen: one <c>scene</c> with a panel in it, for the IDE's UI section to add to.</summary>
    public static string Screen(string module) => $$"""
        module {{module}};
        using ui.ui2d as ui;
        using ui.theme;

        // A UI screen. Its widgets are the entities of the scene below: the IDE's UI section adds, nests and moves them, and
        // writes them here.
        scene Widgets {
            ui.Column Panel {
                ui.Box(minSize: float2(800, 560), padding: 24);
                ui.Stack(direction: ui.Vertical, gap: 16, align: ui.Stretch);
                ui.Style(background: ThemeSurface, textColour: ThemeText, cornerRadius: 8);
                ui.Position(float2(560, 256));
            }
        }

        void Start() { Widgets(); }

        void Frame() { ui.HandleInput(); ui.Layout(); }

        """;

    /// <summary>
    /// <paramref name="text"/> with a new stack's generated names moved from its first name <paramref name="from"/>
    /// to <paramref name="to"/> (<c>new_stack_2</c> → <c>orbit</c>): in its <paramref name="own"/> file, while it still
    /// declares the generated singleton, it and its look; in a user of it, the singleton.
    /// A name already taken in the text is left as it was.
    /// </summary>
    internal static string Renamed(string text, string from, string to, bool own)
    {
        if (from == to || own && !Regex.IsMatch(text, $@"\bsingleton\s+{Pascal(from)}\s*:"))
            return text;
        (string Old, string New)[] parts = own
            ? [(Pascal(from), Pascal(to)), (Pascal(from) + "Look", Pascal(to) + "Look")]
            : [(Pascal(from), Pascal(to))];
        foreach ((string old, string @new) in parts)
        {
            if (old != @new && !Word(@new).IsMatch(text))
                text = Word(old).Replace(text, @new);
        }
        return text;
    }

    /// <summary>The names <see cref="Renamed"/> changes in a stack's own file, old to new.</summary>
    internal static Dictionary<string, string> Renames(string from, string to) => new()
    {
        [Pascal(from)] = Pascal(to),
        [Pascal(from) + "Look"] = Pascal(to) + "Look",
    };

    /// <summary>A whole identifier.</summary>
    private static Regex Word(string name) => new($@"(?<![A-Za-z0-9_]){Regex.Escape(name)}(?![A-Za-z0-9_])");

    /// <summary><c>new_stack_2</c> as <c>NewStack2</c>.</summary>
    private static string Pascal(string name) =>
        string.Concat(name.Split('_', '-').Where(part => part.Length > 0).Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
}
