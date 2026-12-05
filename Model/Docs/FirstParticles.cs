namespace Xanadu.Model.Docs;

/// <summary>"Your first particles": from a crowd of copies to a living, pushed-about swarm, in six steps.</summary>
internal static class FirstParticles
{
    private const string Folder = "Assets/DocShaders/particles/";

    public static DocPage Page { get; } = new DocPage("PARTICLES", "Your first particles")
        .Text(
            "Particles are lots of small things, each going its own way: sparks, rain, smoke, confetti. The " +
            "graphics card moves them all at once and draws them all at once, so thousands cost little. In a " +
            "stack, that is something that remembers them, a system that moves them and a draw with a copy for " +
            "each that shows them.\n\n" +
            "We'll build a fountain of sparks, one step at a time. Each step opens in the editor below: change " +
            "anything and the picture follows as you type. RESET puts the step back; nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A crowd. speck is a draw: its body rasters the item's quad (raster 4 corners of corner as strip), " +
                "and each i < COUNT draws it 400 times, i saying which one. corner places the quad's corners; the " +
                "each fragment block merges a colour into the frame. Nothing is remembered: each dot works out " +
                "where it is from its number and the time, so it can only follow a path you can write down.",
                Folder + "1_crowd"),
            new DocStep(
                "Memory. list Dot dots[COUNT] keeps a position and a velocity for every dot from frame to frame. " +
                "move runs over each row of dots, handed that dot (inout: it may change it), steps it by dt, the " +
                "frame's seconds, and turns it round at the walls; what it changes is kept. speck now draws a quad " +
                "for each row too, reading it (in). Nobody says the order: move writes the dots speck reads, so " +
                "move runs first.",
                Folder + "2_memory"),
            new DocStep(
                "Life and death. Now each spark is an entity of the world, a thing the graphics card keeps for as " +
                "long as it lives, and component Spark says what one carries. Each frame, in Sim, plan works out how " +
                "many are born, bear makes them (spawn, then add s to e), and move runs over each entity with a " +
                "Spark, ages it and lets it go with despawn e when its time is up. query living lists every spark " +
                "alive, fresh at the end of Sim, and speck draws a copy for each entity in it. lived(), 0 at " +
                "birth and 1 at death, drives the size and colour. Move EMITTER or change LIFE.",
                Folder + "3_life"),
            new DocStep(
                "Forces. xanadu.particles has the moves ready made: forced pushes (gravity), dragged slows, " +
                "flowed carries along a swirling wind, bounce keeps them inside walls. Each is one line, and " +
                "their order is yours. Change the numbers at the top.",
                Folder + "4_forces"),
            new DocStep(
                "Looks. Each quad turns to lie along its velocity and stretches with speed. particles.cover draws " +
                "a glow, a dot, a ring, a spark or a square in it, and merge … with blend add adds their light together. " +
                "Change SHAPE to particles.SPARK and see.",
                Folder + "5_looks"),
            new DocStep(
                "A whirlpool. swirled spins particles round a point and pulls them in: move WHIRL into the " +
                "stream. With 20000 of them, coloured by speed, each one fainter, the flow itself shows.",
                Folder + "6_pointer"))
        .Text(
            "That is a particle system: remember, move, draw. Lab/particles goes further on the same world: " +
            "emitters with bursts, rockets that burst into more when they die, trails behind each particle and " +
            "a field they write into and steer by.");
}
