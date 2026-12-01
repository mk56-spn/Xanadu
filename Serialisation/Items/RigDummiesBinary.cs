using System.IO;
using Xanadu.Core.Items;
using Xanadu.Core.Storage;
using Xanadu.Model.Animation;

namespace Xanadu.Serialisation.Items;

/// <summary>Binary serialization for Phase 2 rig modules (<see cref="RigBridge"/> and <see cref="XifClipMask"/>).</summary>
internal static class RigDummiesBinary
{
    private const uint MaxPins = 4096;

    public static void Index(XifModule module, StringTable strings)
    {
        switch (module)
        {
            case RigBridge bridge:
                strings.Add(bridge.TopLeftBone);
                strings.Add(bridge.TopRightBone);
                strings.Add(bridge.BottomLeftBone);
                strings.Add(bridge.BottomRightBone);
                strings.Add(bridge.BoneA);
                strings.Add(bridge.BoneB);
                foreach (RigVertexPin pin in bridge.Pins)
                    strings.Add(pin.BoneId);
                break;
            case XifClipMask mask:
                strings.Add(mask.MaskAttachmentId);
                break;
        }
    }

    public static void WriteBridge(BinaryWriter writer, RigBridge bridge, StringTable strings)
    {
        writer.Write((byte)bridge.Kind);
        writer.Write((uint)bridge.Pins.Count);
        foreach (RigVertexPin pin in bridge.Pins)
        {
            writer.Write(pin.PolygonIndex);
            writer.Write(pin.PointIndex);
            strings.WriteIndex(writer, pin.BoneId);
            writer.Write(pin.LocalOffset.X);
            writer.Write(pin.LocalOffset.Y);
            writer.Write(pin.Weight);
        }
        strings.WriteIndex(writer, bridge.TopLeftBone);
        strings.WriteIndex(writer, bridge.TopRightBone);
        strings.WriteIndex(writer, bridge.BottomLeftBone);
        strings.WriteIndex(writer, bridge.BottomRightBone);
        writer.Write(bridge.TopMargin);
        writer.Write(bridge.BottomMargin);
        writer.Write(bridge.WaistPinch);
        strings.WriteIndex(writer, bridge.BoneA);
        strings.WriteIndex(writer, bridge.BoneB);
        writer.Write(bridge.StartWidth);
        writer.Write(bridge.MidWidth);
        writer.Write(bridge.EndWidth);
        writer.Write(bridge.CapRoundness);
        writer.Write(bridge.ElbowBulge);
        writer.Write(bridge.Fill.R);
        writer.Write(bridge.Fill.G);
        writer.Write(bridge.Fill.B);
        writer.Write(bridge.Fill.A);
    }

    public static RigBridge ReadBridge(BinaryReader reader, StringTable strings)
    {
        byte rawKind = reader.ReadByte();
        var kind = (RigBridgeKind)rawKind;
        if (!Enum.IsDefined(kind))
            throw new FormatException($"Unknown RigBridgeKind value {rawKind}.");

        uint pinCount = reader.ReadUInt32();
        if (pinCount > MaxPins)
            throw new FormatException($"Too many bridge pins ({pinCount}).");

        var bridge = new RigBridge { Kind = kind };
        for (uint i = 0; i < pinCount; i++)
        {
            bridge.Pins.Add(new RigVertexPin(
                reader.ReadInt32(),
                reader.ReadInt32(),
                strings.ReadIndex(reader),
                new Vector2(reader.ReadSingle(), reader.ReadSingle()),
                reader.ReadSingle()));
        }

        bridge.TopLeftBone = strings.ReadIndex(reader);
        bridge.TopRightBone = strings.ReadIndex(reader);
        bridge.BottomLeftBone = strings.ReadIndex(reader);
        bridge.BottomRightBone = strings.ReadIndex(reader);
        bridge.TopMargin = reader.ReadSingle();
        bridge.BottomMargin = reader.ReadSingle();
        bridge.WaistPinch = reader.ReadSingle();
        bridge.BoneA = strings.ReadIndex(reader);
        bridge.BoneB = strings.ReadIndex(reader);
        bridge.StartWidth = reader.ReadSingle();
        bridge.MidWidth = reader.ReadSingle();
        bridge.EndWidth = reader.ReadSingle();
        bridge.CapRoundness = reader.ReadSingle();
        bridge.ElbowBulge = reader.ReadSingle();
        bridge.Fill = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return bridge;
    }

    public static void WriteClipMask(BinaryWriter writer, XifClipMask mask, StringTable strings)
    {
        writer.Write(mask.Enabled);
        strings.WriteIndex(writer, mask.MaskAttachmentId);
    }

    public static XifClipMask ReadClipMask(BinaryReader reader, StringTable strings) => new()
    {
        Enabled = reader.ReadBoolean(),
        MaskAttachmentId = strings.ReadIndex(reader),
    };
}
