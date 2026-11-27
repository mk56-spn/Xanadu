namespace Xanadu.Model.Docs;

/// <summary>"Your first 2D shadowed box": a shader built up in six steps, each opened in the editor to try out.</summary>
internal static class FirstBox
{
    private const string Folder = "Assets/DocShaders/first_box/";

    public static DocPage Page { get; } = new DocPage("FIRST SHADOWED BOX", "Your first 2D shadowed box")
        .Text(
            "A shader is a small program the graphics card runs once for every pixel of a rectangle, all at the same " +
            "time. It gets told where the pixel is and hands back that pixel's colour. That's the whole job: everything " +
            "below is working out a colour from a position.\n\n" +
            "We'll build a white box with a soft shadow under it, one step at a time. Each step opens in the editor " +
            "below: change anything and the picture follows as you type. RESET puts the step back; nothing is saved.")
        .Walkthrough(
            new DocStep("A background. shade runs for every pixel; returning the same colour everywhere fills the rectangle.",
                Folder + "1_background"),
            new DocStep(
                "A box. Box makes a shape: here 240 pixels wide and 160 high. Shapes start at the middle of the " +
                "rectangle. paint covers the colour so far with white wherever the pixel is inside the box.",
                Folder + "2_box"),
            new DocStep("Rounded corners. Box takes a second number, the radius of its corners in pixels.",
                Folder + "3_rounded"),
            new DocStep(
                "A shadow. The shadow is just the box again, moved down and to the right, painted in see-through " +
                "black. Order matters: paint the shadow first, then the box on top of it.",
                Folder + "4_shadow"),
            new DocStep(
                "Softening it. filled(40) turns a shape into how much of the pixel it covers, blending from 1 to 0 " +
                "over 40 pixels at the edge instead of one. Painting with that number gives a blurred edge.",
                Folder + "5_soft_shadow"),
            new DocStep(
                "Making it float. time counts seconds, so sin(time * 2) swings back and forth. As the box rises, " +
                "the shadow drops a little, spreads out and fades, the way a real one does as something lifts off a table.",
                Folder + "6_floating"));
}
