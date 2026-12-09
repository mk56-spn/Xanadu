module editor.graph_board;

// The GRAPH board's wires (HostCore/Tools/ShaderEditing/GraphUnderlay.cs): the shader IDE's render-graph board draws
// its backing, then these, then its boxes. The host sends the board's wires cut into straight pieces (`boardWires`), in
// pixels of the board's area from its top-left corner (`area` is the area's size in those pixels), already panned and
// zoomed. Each piece is a quad round its line (board_wire_corners); its look (Fragments/editor/graph_board.frag.xs)
// draws a line with a faint glow, fading from its writer's colour to its reader's, carrying dots from writer to reader
// (both ways for a read-write).
public component BoardWires {
    /// The board's area, in the pixels the wires are in.
    float2 area = float2(1, 1);
    /// The board's zoom: lines and dots scale with the boxes.
    float zoom = 1;
}

/// One straight piece of a wire, a to b, and how far along its wire a is.
public struct BoardWire {
    float2 a;
    float2 b;
    float along;    // the wire's length up to a
    float total;    // the whole wire's length
    float both;     // 1 when it points both ways
    float spare;
    float4 from;    // the colour at the wire's start
    float4 to;      // and at its end
};

inbox BoardWire boardWires;

/// How far a piece's quad reaches past its line, at zoom 1.
public const float BoardWireReach = 14;

// Doll 1: the board's pieces, straight from the inbox, as its mesh; none while nothing came this frame.
system board_wires_bind
    each entity e (in BoardWires b, in DrawRect r)
{
    if (boardWires.count == 0u) {
        remove DynamicMesh from e;
        return;
    }
    FrameSlice<BoardWire> slice;
    slice.baseAddr = uint64_t(boardWires);
    slice.count = boardWires.count;
    add DynamicMesh(slice) to e;
}

// Doll 2: a piece's quad round its line; `local` is along it from a, and across it, in the area's pixels.
system board_wire_corners
    each corner c < 6 of BoardWire w of entity e (in BoardWires b)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float4 rect = get<DrawRect>(e.id).rect;
    float run = distance(w.a, w.b);
    float2 along = run > 0.0 ? (w.b - w.a) / run : float2(1.0, 0.0);
    float reach = BoardWireReach * b.zoom;
    float2 local = float2(lerp(-reach, run + reach, uv.x), lerp(-reach, reach, uv.y));
    float2 p = w.a + along * local.x + float2(-along.y, along.x) * local.y;
    c.place(rect.xy + p * rect.zw / max(b.area, float2(1.0, 1.0)), uv, local, float2(run + 2.0 * reach, 2.0 * reach));
}
