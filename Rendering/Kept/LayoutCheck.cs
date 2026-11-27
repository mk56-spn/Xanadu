using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Layout on the GPU checked against the CPU's while both run (Assets/Shaders/Engine/canvas/layout.slang,
/// <c>checkLayout</c>): with <c>XANADU_LAYOUT_CHECK=1</c>, once a second, how many rows the GPU lays out differently,
/// and the first few with what the CPU mirrored for them, to see why.
/// </summary>
internal static class LayoutCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("XANADU_LAYOUT_CHECK") == "1";
    private const int Every = 60, Shown = 8;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Line(uint A, uint B, uint C, uint D);

    public static void Report(CanvasMaterial canvasStack, long frame, ArchetypeQuery<ResidentGpu> trees)
    {
        if (!On || frame % Every != 0 || !canvasStack.Reports.TryGetValue("layoutCheck", out byte[]? bytes))
            return;

        ReadOnlySpan<Line> lines = MemoryMarshal.Cast<byte, Line>(bytes);
        Line head = lines[0];
        Console.WriteLine($"layout check: {head.A} rows, {head.B} sizes off, {head.C} places off");
        var byIndex = new Dictionary<uint, HostResidentTree>();
        trees.Each(new Collect(byIndex));
        for (int i = 1; i <= Math.Min(Shown, (int)head.D) && i < lines.Length; i++)
        {
            Line line = lines[i];
            uint off = line.B >> 16;
            if (!byIndex.TryGetValue(line.B & 0xFFFF, out HostResidentTree? tree) || line.A >= tree.SlotCount)
                continue;
            int slot = (int)line.A;
            ResidentRows rows = tree.Rows;
            Vector4 box = rows.Get(ResidentColumns.DrawnBoxes, slot, Vector4.Zero);
            Vector2 at = rows.Get(ResidentColumns.Positions, slot, Vector2.Zero);
            ResidentContainer container = rows.Get(ResidentColumns.Containers, slot, default(ResidentContainer));
            ResidentFlex flex = rows.Get(ResidentColumns.Flexes, slot, default(ResidentFlex));
            uint parent = rows.Parents[slot];
            ResidentContainer above = parent == ResidentRows.NoParent ? default : rows.Get(ResidentColumns.Containers, (int)parent, default(ResidentContainer));
            Console.WriteLine($"  row {slot} ({((off & 1) != 0 ? "size" : "")}{((off & 2) != 0 ? " place" : "")}): gpu {Halves(line.C)} at {Halves(line.D)}; " +
                $"box {box.Z - box.X}x{box.W - box.Y} at {at}, container {container.Flags:x}, flex {flex.Flags:x} natural {flex.Natural} grow {flex.Grow}, " +
                $"parent {parent} container {above.Flags:x} main {above.Main} cross {above.Cross}");
        }
    }

    private static string Halves(uint packed) => $"{(float)BitConverter.UInt16BitsToHalf((ushort)packed)}, {(float)BitConverter.UInt16BitsToHalf((ushort)(packed >> 16))}";

    private readonly struct Collect(Dictionary<uint, HostResidentTree> into) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu) => into[gpu.Tree.Index] = gpu.Tree;
    }
}
