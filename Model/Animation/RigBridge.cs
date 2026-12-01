using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Model.Animation;

/// <summary>How a <see cref="RigBridge"/> deforms or generates geometry from bones.</summary>
public enum RigBridgeKind : byte
{
    /// <summary>Pins specific vertices/control points of the node's own polygons to bones.</summary>
    Pins = 0,

    /// <summary>Generates a smooth 4-corner GPU-curved torso bridging shoulders and hips.</summary>
    TorsoQuad = 1,

    /// <summary>Generates a tapered GPU-curved capsule bridging two limb joints.</summary>
    LimbTube = 2,
}

/// <summary>Binds one vertex or Bezier control point to a bone in bone-local coordinates.</summary>
public readonly record struct RigVertexPin(
    int PolygonIndex,
    int PointIndex,
    string BoneId,
    Vector2 LocalOffset,
    float Weight = 1f);

/// <summary>
/// Zero-weight-painting 2D shape bridging module: binds vertices directly to bones,
/// bridges a 4-corner torso between shoulders and hips, or generates a tapered
/// Bezier limb tube between two joints.
/// </summary>
public sealed class RigBridge : XifModule
{
    public RigBridgeKind Kind { get; set; } = RigBridgeKind.Pins;

    /// <summary>Vertex pins used when <see cref="Kind"/> is <see cref="RigBridgeKind.Pins"/>.</summary>
    public List<RigVertexPin> Pins { get; init; } = [];

    // --- TorsoQuad settings ---
    public string TopLeftBone { get; set; } = RigCanonicalBones.ShoulderL;
    public string TopRightBone { get; set; } = RigCanonicalBones.ShoulderR;
    public string BottomLeftBone { get; set; } = RigCanonicalBones.HipL;
    public string BottomRightBone { get; set; } = RigCanonicalBones.HipR;
    public float TopMargin { get; set; } = 8f;
    public float BottomMargin { get; set; } = 6f;
    public float WaistPinch { get; set; } = 0.16f;

    // --- LimbTube settings ---
    public string BoneA { get; set; } = "";
    public string BoneB { get; set; } = "";
    public float StartWidth { get; set; } = 14f;
    public float MidWidth { get; set; } = 12f;
    public float EndWidth { get; set; } = 9f;
    public float CapRoundness { get; set; } = 0.7f;
    public float ElbowBulge { get; set; } = 0.1f;

    /// <summary>Fill color for procedural bridge modes (<see cref="RigBridgeKind.TorsoQuad"/> and <see cref="RigBridgeKind.LimbTube"/>).</summary>
    public Color Fill { get; set; } = new("#4b5563");

    public static RigBridge Torso(Color fill, float topMargin = 8f, float bottomMargin = 6f, float waistPinch = 0.16f) => new()
    {
        Kind = RigBridgeKind.TorsoQuad,
        TopMargin = topMargin,
        BottomMargin = bottomMargin,
        WaistPinch = waistPinch,
        Fill = fill,
    };

    public static RigBridge LimbTube(
        string boneA,
        string boneB,
        Color fill,
        float startWidth = 14f,
        float midWidth = 12f,
        float endWidth = 9f,
        float capRoundness = 0.7f,
        float elbowBulge = 0.1f) => new()
    {
        Kind = RigBridgeKind.LimbTube,
        BoneA = boneA,
        BoneB = boneB,
        StartWidth = startWidth,
        MidWidth = midWidth,
        EndWidth = endWidth,
        CapRoundness = capRoundness,
        ElbowBulge = elbowBulge,
        Fill = fill,
    };

    public override XifModule Copy() => new RigBridge
    {
        Kind = Kind,
        Pins = [.. Pins],
        TopLeftBone = TopLeftBone,
        TopRightBone = TopRightBone,
        BottomLeftBone = BottomLeftBone,
        BottomRightBone = BottomRightBone,
        TopMargin = TopMargin,
        BottomMargin = BottomMargin,
        WaistPinch = WaistPinch,
        BoneA = BoneA,
        BoneB = BoneB,
        StartWidth = StartWidth,
        MidWidth = MidWidth,
        EndWidth = EndWidth,
        CapRoundness = CapRoundness,
        ElbowBulge = ElbowBulge,
        Fill = Fill,
    };

    public override bool Same(XifModule other)
    {
        if (other is not RigBridge b || Kind != b.Kind || Pins.Count != b.Pins.Count ||
            TopLeftBone != b.TopLeftBone || TopRightBone != b.TopRightBone ||
            BottomLeftBone != b.BottomLeftBone || BottomRightBone != b.BottomRightBone ||
            TopMargin != b.TopMargin || BottomMargin != b.BottomMargin || WaistPinch != b.WaistPinch ||
            BoneA != b.BoneA || BoneB != b.BoneB ||
            StartWidth != b.StartWidth || MidWidth != b.MidWidth || EndWidth != b.EndWidth ||
            CapRoundness != b.CapRoundness || ElbowBulge != b.ElbowBulge || Fill != b.Fill)
        {
            return false;
        }
        for (int i = 0; i < Pins.Count; i++)
        {
            if (Pins[i] != b.Pins[i])
                return false;
        }
        return true;
    }

    /// <summary>
    /// Evaluates this bridge into a transient <see cref="XifGeometry"/> in rig space.
    /// Returns null if required bones are missing.
    /// </summary>
    public XifGeometry? Evaluate(
        RigPackage package,
        Transform2D[] worldBones,
        Transform2D attachmentWorld,
        XifGeometry? sourceGeometry) => Kind switch
    {
        RigBridgeKind.TorsoQuad => EvaluateTorsoQuad(package, worldBones),
        RigBridgeKind.LimbTube => EvaluateLimbTube(package, worldBones),
        _ => EvaluatePins(package, worldBones, attachmentWorld, sourceGeometry),
    };

    private XifGeometry? EvaluatePins(
        RigPackage package,
        Transform2D[] worldBones,
        Transform2D attachmentWorld,
        XifGeometry? sourceGeometry)
    {
        if (sourceGeometry is null || sourceGeometry.Polygons.Count == 0)
            return null;

        var result = (XifGeometry)sourceGeometry.Copy();
        for (int p = 0; p < result.Polygons.Count; p++)
        {
            List<Vector2> pts = result.Polygons[p].Points;
            for (int i = 0; i < pts.Count; i++)
                pts[i] = attachmentWorld * pts[i];
        }

        // Accumulate weighted bone pin positions per (polygon, point).
        var sums = new Dictionary<(int Poly, int Point), (Vector2 Pos, float Weight)>();
        foreach (RigVertexPin pin in Pins)
        {
            if (pin.Weight <= 0f || pin.PolygonIndex < 0 || pin.PolygonIndex >= result.Polygons.Count)
                continue;
            if (pin.PointIndex < 0 || pin.PointIndex >= result.Polygons[pin.PolygonIndex].Points.Count)
                continue;
            int bone = RigRig.FindBone(package, pin.BoneId);
            if (bone < 0 || bone >= worldBones.Length)
                continue;

            Vector2 world = worldBones[bone] * pin.LocalOffset;
            var key = (pin.PolygonIndex, pin.PointIndex);
            sums[key] = sums.TryGetValue(key, out (Vector2 Pos, float Weight) existing)
                ? (existing.Pos + world * pin.Weight, existing.Weight + pin.Weight)
                : (world * pin.Weight, pin.Weight);
        }

        foreach (KeyValuePair<(int Poly, int Point), (Vector2 Pos, float Weight)> entry in sums)
        {
            if (entry.Value.Weight > 1e-6f)
                result.Polygons[entry.Key.Poly].Points[entry.Key.Point] = entry.Value.Pos / entry.Value.Weight;
        }
        return result;
    }

    private XifGeometry? EvaluateTorsoQuad(RigPackage package, Transform2D[] worldBones)
    {
        int iTl = RigRig.FindBone(package, TopLeftBone);
        int iTr = RigRig.FindBone(package, TopRightBone);
        int iBl = RigRig.FindBone(package, BottomLeftBone);
        int iBr = RigRig.FindBone(package, BottomRightBone);
        if (iTl < 0 || iTr < 0 || iBl < 0 || iBr < 0 ||
            iTl >= worldBones.Length || iTr >= worldBones.Length ||
            iBl >= worldBones.Length || iBr >= worldBones.Length)
        {
            return null;
        }

        Vector2 tl = worldBones[iTl].Origin;
        Vector2 tr = worldBones[iTr].Origin;
        Vector2 bl = worldBones[iBl].Origin;
        Vector2 br = worldBones[iBr].Origin;

        Vector2 topMid = (tl + tr) * 0.5f;
        Vector2 botMid = (bl + br) * 0.5f;
        Vector2 up = topMid - botMid;
        float height = up.Length();
        up = height > 1e-3f ? up / height : new Vector2(0f, -1f);
        Vector2 right = new(-up.Y, up.X);

        // Enforce a minimum torso silhouette thickness even at extreme 90° yaw.
        const float MinHalfWidth = 9f;
        if (MathF.Abs((tr - tl).Dot(right)) < MinHalfWidth * 2f)
        {
            tl = topMid - right * MinHalfWidth;
            tr = topMid + right * MinHalfWidth;
        }
        if (MathF.Abs((br - bl).Dot(right)) < MinHalfWidth * 1.6f)
        {
            bl = botMid - right * (MinHalfWidth * 0.8f);
            br = botMid + right * (MinHalfWidth * 0.8f);
        }

        // Keep left/right ordering consistent so the polygon never self-intersects on twist.
        if ((tr - tl).Dot(right) < 0f)
            (tl, tr) = (tr, tl);
        if ((br - bl).Dot(right) < 0f)
            (bl, br) = (br, bl);

        tl += up * (TopMargin * 0.5f);
        tr += up * (TopMargin * 0.5f);
        bl -= up * (BottomMargin * 0.5f);
        br -= up * (BottomMargin * 0.5f);

        float avgWidth = ((tr - tl).Length() + (br - bl).Length()) * 0.5f;
        float pinch = Math.Clamp(WaistPinch, -0.4f, 0.45f) * avgWidth;

        Vector2 topCtrl = (tl + tr) * 0.5f + up * TopMargin;
        Vector2 rightCtrl = (tr + br) * 0.5f - right * pinch;
        Vector2 botCtrl = (br + bl) * 0.5f - up * BottomMargin;
        Vector2 leftCtrl = (bl + tl) * 0.5f + right * pinch;

        var geometry = new XifGeometry();
        geometry.Polygons.Add(new XifPolygon
        {
            Kind = XifShapeKind.Curve,
            Fill = Fill,
            Points = [tl, topCtrl, tr, rightCtrl, br, botCtrl, bl, leftCtrl],
        });
        return geometry;
    }

    private XifGeometry? EvaluateLimbTube(RigPackage package, Transform2D[] worldBones)
    {
        int iA = RigRig.FindBone(package, BoneA);
        int iB = RigRig.FindBone(package, BoneB);
        if (iA < 0 || iA >= worldBones.Length)
            return null;

        Vector2 a = worldBones[iA].Origin;
        Vector2 b;
        if (iB >= 0 && iB < worldBones.Length)
        {
            b = worldBones[iB].Origin;
        }
        else
        {
            Vector2 tip = package.Skeleton.Bones[iA].Tip;
            b = tip.LengthSquared() > 1e-3f ? worldBones[iA] * tip : a + new Vector2(0f, MathF.Max(StartWidth, 12f));
        }

        Vector2 delta = b - a;
        float len = delta.Length();
        Vector2 dir = len > 1e-3f ? delta / len : new Vector2(0f, 1f);
        if (len < 2f)
            b = a + dir * 2f;
        Vector2 perp = new(-dir.Y, dir.X);

        float rA = MathF.Max(1f, StartWidth * 0.5f);
        float rMid = MathF.Max(1f, MidWidth * 0.5f);
        float rB = MathF.Max(1f, EndWidth * 0.5f);
        float capA = rA * Math.Clamp(CapRoundness, 0f, 1.5f);
        float capB = rB * Math.Clamp(CapRoundness, 0f, 1.5f);
        Vector2 mid = (a + b) * 0.5f;

        Vector2 p0 = a - perp * rA;
        Vector2 c0 = a - dir * capA;
        Vector2 p1 = a + perp * rA;
        Vector2 c1 = mid + perp * (rMid * (1f + ElbowBulge));
        Vector2 p2 = b + perp * rB;
        Vector2 c2 = b + dir * capB;
        Vector2 p3 = b - perp * rB;
        Vector2 c3 = mid - perp * (rMid * (1f - ElbowBulge * 0.35f));

        var geometry = new XifGeometry();
        geometry.Polygons.Add(new XifPolygon
        {
            Kind = XifShapeKind.Curve,
            Fill = Fill,
            Points = [p0, c0, p1, c1, p2, c2, p3, c3],
        });
        return geometry;
    }
}
