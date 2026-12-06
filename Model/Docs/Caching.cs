namespace Xanadu.Model.Docs;

/// <summary>"Caching the expensive part": a costly distance field worked out once and lit live, in six steps.</summary>
internal static class Caching
{
    private const string Folder = "Assets/DocShaders/caching/";

    public static DocPage Page { get; } = new DocPage("CACHING", "Caching the expensive part")
        .Text(
            "Some things are slow to work out and then never change. A big knot of curves is a good example: " +
            "finding how far each pixel is from the nearest one takes a lot of sums, and doing them again sixty " +
            "times a second gives the same answer sixty times.\n\n" +
            "So we work it out once, keep it in an image, and only do the cheap part every frame. Each step opens " +
            "in the editor below. RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "The hard way. Sixty Bezier curves, and every pixel measures its distance to all of them, every " +
                "single frame. It looks nice and it's very wasteful. If you raise CURVES a lot, expect things to " +
                "get sluggish.",
                Folder + "1_the_hard_way"),
            new DocStep(
                "Two halves. Same picture, split in two: measure writes each pixel's distance into an image called " +
                "far, and light reads it back (nothing tells it to wait: its code reads far, so it runs after measure) and picks a colour. Nothing is saved yet, both still run every frame, " +
                "but now there's a clean line between the slow part and the quick part.",
                Folder + "2_two_halves"),
            new DocStep(
                "One word. [Cached] in front of far means: fill this once, then leave it alone. measure now runs " +
                "only when it has a reason to, such as you editing the code, a value changing or the size changing. " +
                "The picture is identical, which is exactly the point.",
                Folder + "3_cached"),
            new DocStep(
                "Have fun on top. The curves are frozen in the cache, but light still runs every frame, so the glow " +
                "can breathe and rings can ripple outwards for next to nothing. Distance is wonderfully useful to " +
                "keep: change the numbers in look and invent your own.",
                Folder + "4_live_on_top"),
            new DocStep(
                "The catch. We've asked measure to wobble with time, and... the curves don't budge, even though " +
                "the rings still ripple. measure ran once, saw the time it was then, and was never asked again. " +
                "Change CURVES by one and it refills, frozen in a new pose. Anything that has to move can't live " +
                "inside the cached part.",
                Folder + "5_the_catch"),
            new DocStep(
                "Bend the reading. Here's the way round it: leave the cache alone and wobble where light looks " +
                "things up. The curves sway about and the sixty of them are still only measured once. You can " +
                "slide, spin or zoom a cached thing the same way.",
                Folder + "6_bend_the_reading"))
        .Text(
            "The rule of thumb: cache what's slow and still, keep live what's quick or moving. One thing to watch " +
            "is that changing any of the shader's values refills the cache, even a value only the live part reads, " +
            "so a slider you drag constantly will be paying full price while you drag it.");
}
