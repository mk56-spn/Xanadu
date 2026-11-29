using System.Runtime.InteropServices;
using Xanadu.Rendering.Text;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>Fills the lists a stack asks the host for (<see cref="HostList"/>); data that didn't move isn't sent again.</summary>
internal static class HostFills
{
    /// <summary>The stack's <c>Screen</c> (ui.screen).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private record struct Screen(Vector2 Origin, float Scale, float Unused, Vector2 Size, Vector2 Unused2);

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
