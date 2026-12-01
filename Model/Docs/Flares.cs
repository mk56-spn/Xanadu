namespace Xanadu.Model.Docs;

/// <summary>"Flares and light": building optical lens flares and glows from <c>xanadu.flare</c>, in six steps.</summary>
internal static class Flares
{
    private const string Folder = "Assets/DocShaders/flares/";

    public static DocPage Page { get; } = new DocPage("FLARES", "Flares and light")
        .Text(
            "Bright light doesn't behave like paint. If you add two clamped colours together they hit a wall and " +
            "turn into flat yellow or cyan blocks. Real camera flares add up in linear HDR energy — numbers well " +
            "above 1 — so the brightest middle bleaches naturally towards white, and only get tonemapped back to " +
            "display colours at the very end.\n\n" +
            "xanadu.flare gives you the optical pieces under flare.: cores, atmospheric glows, anamorphic streaks, " +
            "aperture spikes, iris ghosts, coronas and glints. Every piece returns energy you can add with +, then " +
            "finish with flare.toColour. Poke the steps below — RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "Core and atmospheric glow. flare.core is a tight hot centre; flare.glow is an inverse-power halo " +
                "with a long, soft tail that never blows up at zero. flare.hotTint pushes the brightest energy " +
                "towards white, and flare.toColour tonemaps it cleanly with flare.edgeFade so the box edge never shows.",
                Folder + "1_core_and_glow"),
            new DocStep(
                "Anamorphic streaks. Wide cinema lenses stretch bright highlights into a horizontal sweep with a " +
                "slight colour fringe. flare.anamorphic takes a span, thickness, tint, angle and dispersion — try " +
                "changing the angle to 0.3 or cranking dispersion up to 0.35.",
                Folder + "2_streaks"),
            new DocStep(
                "Starbursts and chromatic rings. A camera aperture's blades diffract light into spikes: " +
                "flare.starburst draws the main spikes and dimmer secondary rays between them (try 4 or 8 blades). " +
                "flare.rainbowRing evaluates a soft ring at slightly separated R, G and B radii for a lens-coating halo.",
                Folder + "3_starburst"),
            new DocStep(
                "Optical-axis ghosts. Real lens reflections always sit on the line from the light through the centre " +
                "of the frame to the opposite side. Swing the origin off-centre and flare.ghosts plants a chain of " +
                "soft hexagonal irises along that axis, while flare.causticArc adds a faint glass crescent opposite.",
                Folder + "4_ghosts"),
            new DocStep(
                "Living light. For suns, orbs and sparkles, flare.corona and flare.godRays sample seamless polar " +
                "noise so rays shimmer and drift without any seam, and flare.glint drops in compact twinkling " +
                "4-point sparkles wherever you want a highlight.",
                Folder + "5_living_light"),
            new DocStep(
                "Ready-made presets. When you don't want to wire every piece by hand, flare.cinematic, flare.sun " +
                "and flare.glint bundle them into one call and still return linear HDR energy, so you can layer " +
                "multiple lights with + over any backdrop. Swap flare.cinematic for flare.sun to see the difference.",
                Folder + "6_presets"))
        .Text(
            "Because everything in flare. is plain linear energy, you can mix several light sources in one pass " +
            "before calling flare.toColour once at the end. On a transparent item, return flare.toColour(light, " +
            "flare.edgeFade(i.canvas)) * i.colour directly and let the item's additive blend do the rest.");
}
