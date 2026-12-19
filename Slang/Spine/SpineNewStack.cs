using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A new Spine stack: one module file that runs on its own (Docs/engine.md §2 step 7). Its first system makes one
/// entity over the screen wearing the module's tag; its look paints it. Named for the module, so a rename keeps it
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
            use engine.item;
            import xanadu.art;

            // A new stack. {{name}}_start makes one entity the size of the screen wearing {{tag}}, and {{name}}_look
            // paints every pixel of it: change the look and the game reruns as you type. Add components for what
            // the game holds, systems for what it does, and other modules with `use`.
            public tag {{tag}};

            /// One thread: the entity made on the first frame, then kept the screen's size.
            system {{name}}_start once
            {
                list uint state[1]; // the entity's id + 1

                if (state[0] == 0u) {
                    let s = spawn;
                    add {{tag}} to s;
                    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to s;
                    add Target(FinalFrame) to s;
                    add DrawOrder(0u) to s;
                    state[0] = s.id + 1u;
                    return;
                }
                at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
            }

            system {{name}}_look
                each fragment px of entity e with {{tag}}
            {
                ItemInput i = itemInput(px);
                colour sky = lerp(colours.midnightBlue, colours.darkSlateBlue, i.uv.y);
                let blob = Circle(120 + 20 * sin(time * 2));
                merge lerp(sky, colours.gold, blob.filled(i.canvas.centred, 2)) into e.target with blend mix;
            }

            """;
    }

    /// <summary>
    /// <paramref name="text"/> with a new stack's generated names moved from its first name <paramref name="from"/>
    /// to <paramref name="to"/> (<c>new_stack_2</c> → <c>orbit</c>): in its <paramref name="own"/> file, while it still
    /// declares the generated tag, the tag and the <c>_start</c> and <c>_look</c> systems; in a user of it, the tag.
    /// A name already taken in the text is left as it was.
    /// </summary>
    internal static string Renamed(string text, string from, string to, bool own)
    {
        if (from == to || own && !Regex.IsMatch(text, $@"\btag\s+{Pascal(from)}\s*;"))
            return text;
        (string Old, string New)[] parts = own
            ? [(Pascal(from), Pascal(to)), (from + "_start", to + "_start"), (from + "_look", to + "_look")]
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
        [from + "_start"] = to + "_start",
        [from + "_look"] = to + "_look",
    };

    /// <summary>A whole identifier.</summary>
    private static Regex Word(string name) => new($@"(?<![A-Za-z0-9_]){Regex.Escape(name)}(?![A-Za-z0-9_])");

    /// <summary><c>new_stack_2</c> as <c>NewStack2</c>.</summary>
    private static string Pascal(string name) =>
        string.Concat(name.Split('_', '-').Where(part => part.Length > 0).Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
}
