namespace Xanadu.Model.Docs;

/// <summary>"Mirrors and copies": the ops that turn one shape into many or into another, in seven steps.</summary>
internal static class Mirroring
{
    private const string Folder = "Assets/DocShaders/mirroring/";

    public static DocPage Page { get; } = new DocPage("MIRRORING", "Mirrors and copies")
        .Text(
            "Here's a nice secret about shaders: a hundred copies of a shape can cost about the same as one. We " +
            "don't draw each copy. Instead each pixel gets folded back to where the one real shape is, and asks " +
            "\"am I inside it?\" from there.\n\n" +
            "That means you only have to design a little piece, and a mirror or two does the rest. Each step opens " +
            "in the editor below, so have a poke. RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "One wing. Nothing clever yet: a rounded box, tilted, and pushed over to the right. Keep an eye on " +
                "where it sits, because the middle of the picture is about to become a mirror.",
                Folder + "1_one_wing"),
            new DocStep(
                "Mirror it. mirrored() folds the shape down its middle, so the right side shows up on the left too. " +
                "Change the wing's numbers and both sides follow. Try moving it to 30 and the two halves run into " +
                "each other.",
                Folder + "2_mirror"),
            new DocStep(
                "Both ways. mirrored(true, true) folds left to right and top to bottom, so you get four for the " +
                "price of one. The result is still just a shape, which is why the whole thing can spin.",
                Folder + "3_both_ways"),
            new DocStep(
                "A ring. repeated(count, radius) sets copies round in a circle, each one facing outwards. Change " +
                "COUNT and RADIUS. Make the radius small and they overlap into one flower.",
                Folder + "4_ring"),
            new DocStep(
                "A grid. tiled(spacing) goes on for ever in every direction. Give it a second number and it stops " +
                "after that many either side, which is the gold patch in the middle. Bring SPACING down until the " +
                "stars start touching.",
                Folder + "5_grid"),
            new DocStep(
                "Changing the shape itself. These ones don't make copies, they make something new: elongated " +
                "stretches a circle into a pill, hollowed turns a disc into a ring, and grown puffs a star up. " +
                "They stack, so try hollowed on the pill.",
                Folder + "6_reshaping"),
            new DocStep(
                "A kaleidoscope. This time we fold space rather than one shape: pattern.slice cuts the picture into " +
                "wedges, and anything drawn at slice.local appears in every one of them. The abs line adds a mirror " +
                "inside each wedge. Delete it and see the seams appear, then try 3 SLICES, or 24.",
                Folder + "7_kaleidoscope"))
        .Text(
            "One thing to remember: order matters. Moving a shape and then mirroring it gives you two apart, while " +
            "mirroring and then moving it slides the pair along together. When something lands in a strange place, " +
            "that's the first thing to check.");
}
