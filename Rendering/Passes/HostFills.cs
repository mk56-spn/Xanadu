using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Text;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// Fills the lists a stack asks the host for (<see cref="HostList"/>) before the render graph begins its frame, so the
/// graph never mutates <see cref="CanvasMaterial.Lists"/> during execution and newly shaped <c>wordFields</c> upload
/// the same frame. Data that didn't move isn't sent again.
/// </summary>
internal static class HostFills
{
    /// <summary>The stack's <c>Screen</c> (ui.screen).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private record struct Screen(Vector2 Origin, float Scale, float Unused, Vector2 Size, Vector2 Unused2);

    private static readonly HashSet<CanvasMaterial> Prepared = new(ReferenceEqualityComparer.Instance);

    /// <summary>Fills host-owned lists for every material appearing in <paramref name="steps"/>, once per material per frame.</summary>
    public static void Prepare(List<Step> steps, CanvasPipelines pipelines)
    {
        Prepared.Clear();
        for (int s = 0; s < steps.Count; s++)
        {
            Step step = steps[s];
            if (step.Material is not { } material || !Prepared.Add(material))
                continue;
            CanvasEffect effect = pipelines.Effect(material);
            if (effect.Compiled.Build is { Shape.Filled.Length: > 0 } requesting && step.Mesh is { } mesh && step.Start < mesh.Vertices.Count)
                Fill(material, requesting.Shape.Filled, mesh.Vertices[(int)step.Start].Rest);
        }
    }

    /// <param name="item">The item's quad at rest on the target: where a screen sits.</param>
    public static void Fill(CanvasMaterial material, HostList[] filled, RestFrame item)
    {
        foreach (HostList list in filled)
        {
            switch (list.Kind)
            {
                case "Words":
                    HostWords.Fill(material.Lists, list);
                    break;
                case "Typeset":
                    HostWords.Typeset(material, list);
                    break;
                default:
                    Place(material.Lists, list, item);
                    break;
            }
        }
    }

    /// <summary>The design space fitted in the middle of the item, its shape kept.</summary>
    private static void Place(HostLists lists, HostList list, RestFrame item)
    {
        var design = new Vector2(list.Numbers[0], list.Numbers[1]);
        var box = new Vector2(item.XAxis.Length(), item.YAxis.Length());
        float scale = Math.Max(1e-3f, Math.Min(box.X / design.X, box.Y / design.Y));
        Screen screen = new(item.Corner + (box - design * scale) * 0.5f, scale, 0, design, default);
        lists.Size(list.Name, 1);
        lists.Set<Screen>(list.Name, [screen]);
    }
}
