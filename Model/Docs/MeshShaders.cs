namespace Xanadu.Model.Docs;

/// <summary>"Mesh shaders": a draw that makes its own corners and triangles, and a task stage in front of it, in five steps.</summary>
internal static class MeshShaders
{
    private const string Folder = "Assets/DocShaders/mesh_shaders/";

    public static DocPage Page { get; } = new DocPage("MESH SHADERS", "Mesh shaders")
        .Text(
            "A mesh shader draws without a grid. Instead of the vertex stage being handed the corners of a " +
            "rectangle, one workgroup makes its own corners and triangles, and the shade colours the pixels they " +
            "cover. In a stack, that is a [MeshDraw]: a function that places corners, and the shade it draws with.\n\n" +
            "It is the tool for what a grid cannot be: a single triangle, a fan, a blade of grass, a page of a mesh " +
            "pool. Each step opens in the editor below: change anything and the picture follows as you type. RESET " +
            "puts the step back; nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A triangle. Threads 0, 1 and 2 each place one corner: m.thread says which. A corner starts on the " +
                "middle of the rectangle, and m.corner.rest is that rectangle, so at(uv) puts a corner on it. " +
                "m.triangle joins three corner numbers: this one joins all three, making one triangle.",
                Folder + "1_triangle"),
            new DocStep(
                "A fan. Thirteen corners, a middle and twelve round it, make twelve triangles: triangle k joins the " +
                "middle and rim corners k and k + 1. Stars, wheels, cones and flowers are all fans.",
                Folder + "2_fan"),
            new DocStep(
                "Colour and uv. A corner carries a colour and a uv, and the shade gets them blended across the " +
                "triangle: i.colour is the corners' colours, i.uv is where at() put them. The shade is a [Draw]'s, " +
                "and still decides the final pixel.",
                Folder + "3_colour"),
            new DocStep(
                "Shapes. A [MeshDraw] can hand back a shape instead of placing corners itself. mesh.Star<6> knows " +
                "it has 13 corners and 12 triangles, so the draw takes its sizes from it and each thread takes its " +
                "own. It sits, turns, moves and colours like the SDF shapes, and i.local is the corner in its own " +
                "space. mesh.Polygon<N>, mesh.Ring<N> and mesh.Quad are the others.",
                Folder + "4_shapes"),
            new DocStep(
                "Copies. each: grid(5, 1) lays five cells across the rectangle and draws a copy in each, one " +
                "workgroup a copy; c is the cell, with its number, its middle and its size. each: a list draws one " +
                "for every thing in it instead.",
                Folder + "5_copies"),
            new DocStep(
                "A task stage. count: asks a function, for each cell, how many to draw before any mesh workgroup " +
                "runs, and 0 skips the cell. Here a wave crosses 48 cells, drawing none, one, two or three stars; " +
                "nth says which of a cell's stars this one is.",
                Folder + "6_task"))
        .Text(
            "That is the whole of it: corners in, triangles out, a shade over them. Underneath, shapes, each: and " +
                "count: are steps 1 to 3 written for you: m.thread, copies: and task: with launch. A workgroup makes 128 corners " +
            "and 128 triangles unless the draw gives sizes, up to 256 of each; counts: gives it its own numbers " +
            "each frame, which is how the mesh pool draws a page a workgroup (counts: pool). A task stage can cull " +
            "what the camera cannot see (Lab/culled_meshes) or pick a level of detail (Lab/lod_meshes). Mesh " +
            "shaders need the device layer: SDL_GPU has none. The reference is Docs/shaders.md.");
}
