namespace Xanadu.Model.Docs;

/// <summary>"How to make a marble game": a rolling marble you steer round a course of pads, built in six steps.</summary>
internal static class MarbleGame
{
    private const string Folder = "Assets/DocShaders/marble/";

    public static DocPage Page { get; } = new DocPage("MARBLE", "How to make a marble game")
        .Text(
            "Let's make a whole game, Marble Blast style: a marble you roll round a course floating in the sky, " +
            "picking up gems and racing the clock to the finish. No game engine, no CPU code. The shader keeps " +
            "the marble's state, reads the keyboard, does the physics and draws the lot.\n\n" +
            "Each step opens in the editor below. Click the preview before you play, so the keys go to the game " +
            "and not the code: WASD or the arrows to roll, Space to jump, R to start again. RESET puts a step " +
            "back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A marble on a floor. record writes the scene down once a frame: a tile copied 20 times each way, " +
                "and an Orb. look shoots it with a camera 800 pixels back, tilted to look down. Up is -y here, so " +
                "the floor's top is y = 0 and the marble sits at y = -RADIUS. Try TILT at 1.2 for a view from above.",
                Folder + "1_a_marble"),
            new DocStep(
                "Pushing it about. A game has to remember things, so resource Marble marble keeps where the marble is " +
                "and how fast it's going from frame to frame. move runs once, on one thread, and its header says " +
                "writes marble; record and look read it, so move goes before anything is drawn. The " +
                "keys add speed, GRIP takes some away, and speed times dt moves it. The camera can only look at " +
                "the middle, so everything is drawn around the marble and the floor slides past instead. Notice it " +
                "glides like a puck, though.",
                Folder + "2_pushing"),
            new DocStep(
                "Rolling. The marble remembers which way its own three axes point, and every frame it turns about " +
                "the line across the way it's going, by how far it went over its radius. That's what rolling " +
                "without slipping means. A white spot on each axis end shows it. Make RADIUS bigger and watch it " +
                "turn slower for the same speed.",
                Folder + "3_rolling"),
            new DocStep(
                "A course, and falling off it. The flat floor becomes five pads, listed as numbers at the top. " +
                "Gravity pulls the marble down every frame, and touch catches it: if the marble is over a pad " +
                "and was above its top last frame, it lands; if it's lower than the top, it bumps off the side. " +
                "Roll off an edge and you drop until move puts you back at the start. Jump up onto the high pad " +
                "on the right, then try changing the pads' numbers to build your own course.",
                Folder + "4_falling"),
            new DocStep(
                "Gems and a finish. Three gems spin over the course; roll through one and its bit goes on in " +
                "gems. Hold all three and the finish pad lights up green: stop on it and the clock, painted over " +
                "the picture in look along with a dot per gem, turns gold. Falling now keeps your gems and your " +
                "time, so falling is the price. Then go for a faster time.",
                Folder + "5_gems_and_finish"),
            new DocStep(
                "Moving pads. The gap to the finish now has a blue pad sliding across it. The trick is padAt: one " +
                "function says where every pad is right now, and both the physics and the picture ask it, so " +
                "they can never disagree. Standing on a pad adds its speed to yours, which is why you ride along. " +
                "Make SWING bigger, or SWAY faster, and time your jumps.",
                Folder + "6_moving"))
        .Text(
            "That's a game. Everything in it is the same loop: remember a few numbers, change them a little " +
            "each frame by some rule, and draw the world from them. From here, a slope is a pad whose top " +
            "depends on where you are on it, a bumper is a pad that throws you back faster than you came, and a " +
            "checkpoint is just a new place for start to put you back.");
}
