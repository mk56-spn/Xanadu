using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A kind of file a stack can be given (an XSlang file, Docs/xslang/grammar.md): a name for the list, a paragraph saying
/// what it is for, the role its entry takes (a stack has each role at most once), and its starting code. Nothing says
/// when its systems run: they order by what they read and write.
/// </summary>
/// <param name="Stem">The file's name before a number: <c>shade.xs</c>, <c>meshes2.xs</c>.</param>
/// <param name="Role">The entry it declares, which the stack can't have twice; null for none.</param>
public sealed record StackPreset(string Name, string Stem, string About, StackRole? Role, string Body)
{
    /// <summary>The file's code.</summary>
    public string Text(string file) => $"// {file}: {Name.ToLowerInvariant()}. {About}\nimport xanadu;\n{Body}";

    /// <summary>Why this preset can't be added to a stack whose files take <paramref name="roles"/>; null when it can.</summary>
    public string? Refused(IReadOnlyCollection<StackRole> roles) =>
        Role is { } role && roles.Contains(role) ? $"The stack has its {ShaderStack.Entries(role)[0]}() already: a stack has one." : null;
}

/// <summary>The presets "+ FILE" offers, in the order it lists them.</summary>
public static class StackPresets
{
    public static readonly IReadOnlyList<StackPreset> All =
    [
        new("Empty", "part",
            "Nothing but the library. Every file is read with the others as one, so this is where shared structs, constants "
            + "and functions go: anything you write here, the other files can use.",
            null, ""),

        new("Shade", "shade",
            "Colours the item. shade runs once for every pixel the item covers and returns that pixel's colour; i holds where "
            + "the pixel is (i.canvas, i.local, i.uv), the time and the item's own colour. The stack has one shade.",
            StackRole.Shade,
            """

            [Default(0.2, 0.6, 1, 1)] uniform colour tint;

            float4 shade(ItemInput i)
            {
                colour c = colours.transparent;
                c.paint(Circle(min(i.canvas.size.x, i.canvas.size.y) * 0.4), tint);
                return c * i.colour;
            }

            """),

        new("Deform", "deform",
            "Moves the item's corners before it is drawn. The quad is cut into a grid ([Grid(columns, rows)]) and deform "
            + "runs on every corner, so the item can wave, bend or bulge; shade then paints the bent shape. The stack has one deform.",
            StackRole.Deform,
            """

            [Default(8)] uniform float height;

            [Grid(16, 1)]
            ItemVertex deform(ItemVertex v)
            {
                v.position.y += sin(time * 4 + v.uv.x * 6) * height * unit;
                return v;
            }

            """),

        new("System", "heights",
            "Work on the GPU every frame. A list keeps its rows from frame to frame; a system runs a thread for each row, "
            + "handed that row (inout: it may change it). Nobody says when it runs: whatever reads heights runs after it.",
            null,
            """

            const uint COUNT = 64;

            list float heights[COUNT];

            // One thread a height: each eases towards a wave.
            system grow each row i (inout float h) in heights
            {
                float wanted = 0.5 + 0.5 * sin(time * 2 + i * 0.3);
                h = lerp(h, wanted, saturate(dt * 4));
            }

            """),

        new("Image pass", "image",
            "Paints an image the size of the item, one thread a pixel, and shows it. Images can be kept from frame to frame "
            + "(kept), remember last frame (previous), or be filled only when the values change (cached): the start of "
            + "blurs, trails and post effects.",
            null,
            """

            image float4 shown;

            system paint each pixel px in shown
            {
                float wave = 0.5 + 0.5 * sin(px.centred.x * 0.05 + time * 3);
                px.value = float4(colours.cyan.rgb * wave, 1);
            }

            present(shown);

            """),

        new("Mesh", "meshes",
            "Corners and triangles made on the GPU: a meshlet is one workgroup, a thread a corner and a triangle, handed to "
            + "the rasterizer whole. A shape (mesh.Star, Polygon, Ring, Quad) gives each thread its own; launch grid(…) "
            + "draws a copy in each cell.",
            null,
            """

            system stars launch grid(4, 1) cell c each meshlet m (mesh.Star<5>)
            {
                m = m.shaped(mesh.Star<5>(0.4 * c.shorter, 0.45).rotated(time).moved(c.middle).coloured(colours.gold));
                raster m

                each fragment ItemInput f
                {
                    merge f.colour into frame;
                }
            }

            """),

        new("Particles", "particles",
            "Many small things born, moved and let go on the GPU. Each is an entity of the world carrying a component; "
            + "systems in Sim make them, move them and let them go, and a draw makes a copy for each one a query lists, "
            + "a count that never leaves the GPU.",
            null,
            """

            const uint CAP = 4096;
            const float LIFE = 1.5;     // seconds

            component Spark
            {
                float2 at;          // pixels from the item's centre
                float2 velocity;    // pixels a second
                float age;
            }

            query sparks = entity with Spark max CAP;

            // 64 born a frame, flung out from the middle.
            system bear of Sim each i < 64
            {
                Entity e = spawn;
                float a = e.random(1) * TAU;
                Spark s;
                s.at = float2(0, 0);
                s.velocity = float2(cos(a), sin(a)) * (80 + 160 * e.random(2));
                s.age = 0;
                add s to e;
            }

            system move of Sim each entity e (inout Spark s)
            {
                s.age += dt;
                if (s.age > LIFE)
                {
                    despawn e;
                    return;
                }
                s.velocity.y += 200 * dt;
                s.at += s.velocity * dt;
            }

            system spark each entity e (in Spark s) from sparks
            {
                ItemVertex corner(uint k)
                {
                    ItemVertex v = item.corner(k);
                    v.position = v.rest.position + s.at + (v.uv - 0.5) * 8;
                    v.local = (v.uv - 0.5) * 8;
                    v.colour = colours.orange.withAlpha(1 - s.age / LIFE);
                    return v;
                }
                raster 4 corners of corner as strip

                each fragment ItemInput f
                {
                    merge float4(f.colour.rgb, f.colour.a * Circle(4).filled(f.local, 1)) into frame;
                }
            }

            """),
    ];
}
