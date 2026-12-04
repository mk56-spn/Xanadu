namespace Xanadu.Model.Docs;

/// <summary>"Moving to the beat": clocks, clips, easings and keys, then the music's beats, in six steps.</summary>
internal static class MovingToTheBeat
{
    private const string Folder = "Assets/DocShaders/beat/";

    public static DocPage Page { get; } = new DocPage("BEAT", "Moving to the beat")
        .Text(
            "In a rhythm game, when something moves matters as much as how it looks. A pop that lands a little " +
            "late feels wrong, even when nobody can say why.\n\n" +
            "xanadu.anim treats timing as values. A clock says where time comes from, a clip is a stretch of time " +
            "on a clock, and keys are values along a clip. Swap the clock for the music's beats and the same code " +
            "dances to the song. Each step opens in the editor below. RESET puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "By the clock. time counts seconds, and sin turns it into a swing. It works, but it never stops, " +
                "and there's no easy way to say \"grow for half a second, starting at 0.2\".",
                Folder + "1_by_the_clock"),
            new DocStep(
                "A clip. clock.looped(2) starts again every two seconds, and clip(0.2, 0.6) is a stretch of it. " +
                "progress is 0 before the clip, climbs to 1 through it, then stays at 1. The bar underneath shows " +
                "the loop, the clip and the playhead. Try clip(1, 0.2) for a quick snap.",
                Folder + "2_a_clip"),
            new DocStep(
                "Easing. The same clip four times, each with a different eased(...). outCubic slows into place, " +
                "outBack overshoots and settles, outBounce lands like a ball. Swap in eases.inOutSine or " +
                "eases.outElastic.",
                Folder + "3_easing"),
            new DocStep(
                "Keys. Keys<float2> holds a value at points along a clip, and at(trip) reads it now. Each key's " +
                "easing shapes the stretch arriving at it. bounced() plays the trip forwards, then back. Keys can " +
                "hold any value that mixes, so the size is keyed too.",
                Folder + "4_keys"),
            new DocStep(
                "On the beat. beat counts music beats: the song's in a level, the editor timeline's (120 a minute) " +
                "here. beats.pulse thumps on each one, beats.alternate bops left and right, beats.bounce(4) springs " +
                "once a bar, and beats.index says which beat it is.",
                Folder + "5_on_the_beat"),
            new DocStep(
                "A whole bar. clock.beats is a clock that counts beats, so every clip from before now runs in " +
                "beats. staggered(k, 0.5) starts each dot half a beat after the last, so the ring fills over one " +
                "bar and starts again. Try eases.outElastic on the dots.",
                Folder + "6_a_bar"))
        .Text(
            "Clips can count from things that happen as well: clock.since(keys.action1) starts a clip when a key " +
            "goes down, and clock.since(events.hit) when a note is hit. The timeline under the editor shows every " +
            "clip the code reads, so you can see when each one plays.");
}
