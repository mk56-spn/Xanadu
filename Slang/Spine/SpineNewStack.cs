using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A new Spine stack: one module file that runs on its own (Docs/engine.md §2 step 7). Its first system makes one
/// entity over the screen wearing the module's tag; its look paints it. Named for the module, so a rename keeps it
/// reading true (<see cref="Renamed"/>).
/// </summary>
public static partial class SpineNewStack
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
    /// A module's text once it is <paramref name="to"/>, no longer <paramref name="from"/>: its <c>module</c> line
    /// says the new name. Unchanged when the line names something else.
    /// </summary>
    public static string Renamed(string text, string from, string to) =>
        ModuleLine().Replace(text, match => match.Groups[2].Value == from ? match.Groups[1].Value + to + match.Groups[3].Value : match.Value, 1);

    /// <summary><c>new_stack_2</c> as <c>NewStack2</c>.</summary>
    private static string Pascal(string name) =>
        string.Concat(name.Split('_', '-').Where(part => part.Length > 0).Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    [GeneratedRegex(@"^(\s*module\s+)([A-Za-z0-9_.]+)(\s*;)", RegexOptions.Multiline)]
    private static partial Regex ModuleLine();
}
