using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>Tuned values (<see cref="SpineTune"/>) put on a world's plan scalars, each written as the type the plan declares.</summary>
internal static class SpineTunes
{
    /// <summary>Sets every tune that names a scalar of <paramref name="plan"/>; the rest are left (code since edited dropped them).</summary>
    public static void Set(IGpuBridge bridge, SpinePlan plan, IEnumerable<SpineTune> tunes)
    {
        foreach ((string name, Vector4 v) in tunes)
            if (plan.Scalars.FirstOrDefault(s => s.Name == name) is { } slot)
                Set(bridge, slot, v);
    }

    private static void Set(IGpuBridge bridge, SpineScalarSlot s, Vector4 v)
    {
        switch (s.Size)
        {
            case 4 when s.Type.StartsWith("uint", StringComparison.Ordinal):
                uint whole = (uint)Math.Max(0f, MathF.Round(v.X));
                bridge.SetScalar(s.Name, in whole);
                break;
            case 4 when s.Type.StartsWith("int", StringComparison.Ordinal):
                int signed = (int)MathF.Round(v.X);
                bridge.SetScalar(s.Name, in signed);
                break;
            case 4:
                float f = v.X;
                bridge.SetScalar(s.Name, in f);
                break;
            case 8:
                var v2 = new Vector2(v.X, v.Y);
                bridge.SetScalar(s.Name, in v2);
                break;
            case 12:
                var v3 = new Vector3(v.X, v.Y, v.Z);
                bridge.SetScalar(s.Name, in v3);
                break;
            default:
                bridge.SetScalar(s.Name, in v);
                break;
        }
    }
}
