namespace Xanadu.Model.Docs;

/// <summary>"Lines, curves and text": Béziers, splines, outlines, digits and labels, in six steps.</summary>
internal static class LinesAndText
{
    private const string Folder = "Assets/DocShaders/lines/";

    public static DocPage Page { get; } = new DocPage("LINES", "Lines, curves and text")
        .Text(
            "Not every shape is a circle or a box. Paths, outlines, numbers and words are shapes too, built from " +
            "points you give them, and they draw, move, halo and glow like any other. Everything a HUD needs is " +
            "here: a combo counter, a score, a meter.\n\n" +
            "Each step opens in the editor below, so have a poke. RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A curve. A Bézier starts at one point, ends at another, and is pulled towards two handles on the " +
                "way without touching them. The handles are moving here. BezierLine draws the curve as a line of " +
                "any thickness.",
                Folder + "1_a_curve"),
            new DocStep(
                "Riding it. curve.at(t) says where the curve is t of the way along, and curve.tangent(t) which way " +
                "it's heading. An Arrow points right until it's turned, so turn it to the tangent's angle. The ticks " +
                "show that t bunches up where the curve bends.",
                Folder + "2_riding_it"),
            new DocStep(
                "Drawing on. A Spline goes through every point you add. tracedTo(progress) draws only the first part " +
                "of it, so a clip makes it draw itself on, and a halo marks the pen. Move a point, or add a ninth.",
                Folder + "3_drawing_on"),
            new DocStep(
                "From points. An Outline is a closed shape through corners you add in order, here a house. A " +
                "Polyline is an open path. Work its points out each frame and you get a moving graph: a sound wave, " +
                "a heart monitor, a meter.",
                Folder + "4_from_points"),
            new DocStep(
                "Numbers. Digits shows a number in seven-segment digits, like a scoreboard. The number is worked out " +
                "on the GPU, so it can be the combo or the score. places fixes how many digits show. A tiny reversed " +
                "clip makes it pop each time it ticks.",
                Folder + "5_numbers"),
            new DocStep(
                "Words. text(\"SCORE \") starts a Text, append adds a number to it, and Label draws it centred. " +
                "sans() sets it in the proportional face. A Letter is one character on its own, so each one can hop " +
                "in turn.",
                Folder + "6_words"))
        .Text(
            "A Text holds up to 20 characters, including Chinese, Japanese and Korean, symbols and emoji, and doesn't wrap. " +
            "For longer writing, use more than one Label, one per line.");
}
