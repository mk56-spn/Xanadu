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
                "Copies. copies: 5 runs the same workgroup five times; copy says which. Copies cost nothing extra " +
                "on the CPU: one workgroup is one copy, however many corners it makes.",
                Folder + "4_copies"),
            new DocStep(
                "A task stage. task: puts a function in front of the mesh stage: for each copy it returns how many " +
                "mesh workgroups to launch, and 0 skips the copy. Here a wave crosses 48 cells, launching none, one, " +
                "two or three stars; launch says which of a copy's workgroups this one is.",
                Folder + "5_task"))
        .Text(
            "That is the whole of it: corners in, triangles out, a shade over them. A workgroup makes 128 corners " +
            "and 128 triangles unless the draw gives sizes, up to 256 of each; counts: gives it its own numbers " +
            "each frame, which is how the mesh pool draws a page a workgroup (counts: pool). A task stage can cull " +
            "what the camera cannot see (Lab/culled_meshes) or pick a level of detail (Lab/lod_meshes). Mesh " +
            "shaders need the device layer: SDL_GPU has none. The reference is Docs/shaders.md.");
}
