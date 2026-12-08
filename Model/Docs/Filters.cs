namespace Xanadu.Model.Docs;

/// <summary>"Filters": a scene drawn into an image, then read back through <c>xanadu.filter</c>, in six steps.</summary>
internal static class Filters
{
    private const string Folder = "Assets/DocShaders/filters/";

    public static DocPage Page { get; } = new DocPage("FILTERS", "Filters and after-effects")
        .Text(
            "A filter doesn't draw anything new. It takes a picture that's already been drawn and reads it back, " +
            "somewhere else, several times, or both, to work out one colour. Blur, glitches, old TVs and " +
            "shockwaves are all done this way.\n\n" +
            "So every step here has two systems. draw paints a little scene into an image, then look reads that " +
            "image through a filter from xanadu.filter. A line slides across the picture: the scene as it is on " +
            "the left, filtered on the right. RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A picture to filter. draw writes the scene into scene, and look wraps it with " +
                "pictures.of(sampled(scene), px.size) so every filter in xanadu.filter can read it through the GPU's " +
                "sampler, then shows it unchanged.",
                Folder + "1_a_picture"),
            new DocStep(
                "Pixels. pixelated reads the picture once per square block, so a whole block gets one colour. " +
                "The block size breathes with time. Try picture.edges(px.uv) or picture.embossed(px.uv) instead.",
                Folder + "2_pixels"),
            new DocStep(
                "An old TV. Several small filters stacked up: the glass bulges (curved), the colours fringe " +
                "(aberrated), and then come scanlines, dark corners, a black rim and grain. Each is one line, so " +
                "take them out one at a time to see what each adds.",
                Folder + "3_old_tv"),
            new DocStep(
                "A shockwave. Distortion is just reading the picture from somewhere else. shockwave says how far " +
                "to push each pixel for a ring racing outwards, and a clip grows the ring. Make the width 120 for " +
                "a slow, heavy wave.",
                Folder + "4_shockwave"),
            new DocStep(
                "Light rays. zoomBlurred smears the picture towards the sun, so everything bright leaves a streak. " +
                "Keep only the bright part of the smear and add it on top, and you get rays. Move the sun's uv and " +
                "watch the rays swing.",
                Folder + "5_light_rays"),
            new DocStep(
                "Brighter than white. Light adds up, so turn the picture linear, then pile rays and a glow on top, " +
                "far past 1. On the left it clips flat. On the right, tonemap.aces rolls it off the way film does. " +
                "Raise EXPOSURE, then try tonemap.agx.",
                Folder + "6_brighter_than_white"))
        .Text(
            "pictures.screen() is a picture too: whatever has been drawn on screen so far. It also has blurrier " +
            "copies of itself, so blurred and bloomed are cheap on it at any size. That's how a level's hit " +
            "effects work.");
}
