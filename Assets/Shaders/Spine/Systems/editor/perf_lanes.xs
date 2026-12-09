module editor.perf_lanes;

// The shader IDE's PERF lanes (HostCore/Tools/ShaderEditing/PerfLanesView.cs): up to 8 passes' GPU timings over the
// last PerfHistory sixtieths of a second (10 s, whatever the frame rate), each a filled sparkline in a lane of its own.
// The host sends every lane's ring (`perfHistory`, lane * PerfHistory + ring index, in ms), its colour (`perfColours`)
// and its ms line (`perfMarks`, a round value; the lane's top is twice it). PerfHistory is PerfTracker.HistoryLength.
public component PerfLanes {
    /// The lanes shown, of those sent.
    int laneCount;
    /// The ring's newest index, 0..PerfHistory-1.
    int head;
    /// The selected lane, or -1.
    int selected = -1;
}

public const int PerfHistory = 600;

inbox float perfHistory;
inbox float4 perfColours;
inbox float perfMarks;
