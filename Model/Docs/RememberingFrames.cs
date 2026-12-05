namespace Xanadu.Model.Docs;

/// <summary>"Remembering the last frame": a dot, then everything that follows from keeping what was drawn, in six steps.</summary>
internal static class RememberingFrames
{
    private const string Folder = "Assets/DocShaders/last_frame/";

    public static DocPage Page { get; } = new DocPage("LAST FRAME", "Remembering the last frame")
        .Text(
            "Normally a shader has the memory of a goldfish. Every frame it starts from nothing, works out each " +
            "pixel's colour, and forgets the lot. That's lovely and simple, right up until you want a trail behind " +
            "something, or smoke, or paint that stays where you put it.\n\n" +
            "So let's give it a memory. The whole trick is two images: one you're drawing now, and one holding what " +
            "you drew last time. Each step opens in the editor below, so change things and see what happens. RESET " +
            "puts a step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "First, the goldfish. A dot flies round in a loop, and that's all you ever see: one dot. Wherever it " +
                "was a moment ago is gone completely, because nothing wrote it down.",
                Folder + "1_forgetting"),
            new DocStep(
                "Now we write it down. shown is the image we draw into, and [History(shown)] image float4 before gives " +
                "us before: what shown held last frame. draw runs once for every pixel of shown, reads the old pixel " +
                "and lays the dot over it. Nothing is ever rubbed out, so the dot paints its whole path. Nothing says " +
                "what runs first: draw writes shown and present(shown) shows it, so draw goes first.",
                Folder + "2_remembering"),
            new DocStep(
                "A little forgetting. Painting for ever gets crowded, so we dim the old picture a bit every frame " +
                "and you get a comet tail. Try LINGER at 0.9 for a long lazy tail, or 0.001 for a short stubby one.",
                Folder + "3_fading"),
            new DocStep(
                "Smearing. Here's where it gets fun: we don't have to read the same pixel back. Average a few " +
                "neighbours and the trail goes soft, and since that happens again every frame, older parts are " +
                "blurrier than new ones. Push SPREAD up and watch it turn to fog.",
                Folder + "4_smearing"),
            new DocStep(
                "Feedback. Read the past from somewhere slightly twisted and slightly closer to the middle, and " +
                "everything old spins and swells away from you. It's a tiny nudge each frame that adds up. Make TURN " +
                "negative, or GROW negative to suck it all inwards instead.",
                Folder + "5_feedback"),
            new DocStep(
                "Your turn to paint. The brush follows your pointer over the preview, and reading from a bit below " +
                "makes the paint float upwards like coloured smoke. Wave it about. Then set RISE to -60 and let it " +
                "drip instead.",
                Folder + "6_painting"))
        .Text(
            "And that's the lot: draw now, read last time, decide how the old picture changes on the way through. " +
            "Ripples, fire, smoke and reaction patterns are all that same loop with a different rule in the middle. " +
            "When what you want to remember is a handful of numbers rather than a picture, such as one light easing " +
            "after the pointer, an update brick (update.slang, a State and an update) keeps it from frame to frame.");
}
