namespace Xanadu.Model.Docs;

/// <summary>"Beams and spotlights": lasers, volumetric cones, ribbons and plasma from <c>xanadu.beams</c>, in five steps.</summary>
internal static class Beams
{
    private const string Folder = "Assets/DocShaders/beams/";

    public static DocPage Page { get; } = new DocPage("BEAMS", "Beams and spotlights")
        .Text(
            "Lasers, concert spotlights and energy arcs share the same secret as lens flares: they add up in " +
            "linear HDR energy so crossing beams get brighter where they overlap and hot cores bleach cleanly " +
            "towards white.\n\n" +
            "xanadu.beams puts them under beams. — and because it speaks the same linear energy as xanadu.flare, " +
            "you can add beams and flares together with + and finish both with one flare.toColour call. Poke the " +
            "steps below — RESET puts a step back, and nothing is saved.\n\n" +
            "xanadu.beams was written by Gemini 4 Neon.")
        .Walkthrough(
            new DocStep(
                "A laser beam. beams.laser draws a tight hot core inside a long inverse-power halo between two " +
                "points, with optional high-frequency flicker. Try widening the glow or turning flicker up to 0.5.",
                Folder + "1_laser"),
            new DocStep(
                "Emitter and impact. beams.laserHit turns that into a complete tinted beam with a bright surge " +
                "racing down its length, an emitter bloom at the start and a hot flare plus sparkle where it hits.",
                Folder + "2_laser_hit"),
            new DocStep(
                "Volumetric spotlights. beams.lightCone casts a dusty concert cone from a lamp origin along an " +
                "angle, softening out with distance and drifting haze. Where two cones cross, their light adds up " +
                "naturally. Try raising dust to 0.8 or narrowing spread to 0.1.",
                Folder + "3_spotlights"),
            new DocStep(
                "Ribbons and plasma. beams.ribbon sends a clean sinusoidal wave between two points, tapering at " +
                "both ends. beams.plasma wraps a turbulent centre filament in two braided energy strands with " +
                "glowing anchors at each end.",
                Folder + "4_ribbons_and_plasma"),
            new DocStep(
                "A full stage show. beams.stageShow rigs twin crossed sweeping spotlights in the top corners, and " +
                "beams.fan radiates a swaying fan of beams from any point — here rising from the bottom of the stage.",
                Folder + "5_stage_show"))
        .Text(
            "Everything under beams. is plain linear HDR light: combine spotlights, lasers, plasma arcs and " +
            "flare. presets in one float3, then call flare.toColour once at the end.");
}
