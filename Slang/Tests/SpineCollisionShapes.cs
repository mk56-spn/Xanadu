using System;
using System.Collections.Generic;

namespace Xanadu.Slang.Tests;

/// <summary>Random shapes and the CPU brute-force reference for the collision tests.</summary>
internal static class SpineCollisionShapes
{
    internal readonly record struct Row(uint X, uint Y, uint Z, uint W);

    internal enum Kind : uint { Circle = 0, Box2D = 1, Sphere = 2, Box3D = 3 }

    internal readonly record struct Shape(uint Kind, float X, float Y, float Z, float P0, float P1, float P2, uint Layer, uint Mask);

    internal static Shape[] Random(int count, uint seed)
    {
        var rng = new Random((int)seed);
        var list = new Shape[count];
        uint[] layers = [1u, 2u, 4u];
        uint[] masks = [7u, 1u, 2u, 4u];
        for (int i = 0; i < count; i++)
        {
            uint kind = (uint)(i % 4);
            uint layer = layers[i % 3];
            uint mask = masks[(i * 7 + (int)seed) % 4];
            float u = (float)rng.NextDouble();
            float v = (float)rng.NextDouble();
            float w = (float)rng.NextDouble();
            float r = 0.2f + 0.8f * (float)rng.NextDouble();
            // Centred on the origin so negative cells (floor, wrapped tile bits) are covered too.
            list[i] = kind <= 1u
                ? new Shape(kind, u * 80.0f - 40.0f, v * 80.0f - 40.0f, 0.0f, r, 0.3f + 0.7f * w, 0, layer, mask)
                : new Shape(kind, u * 80.0f - 40.0f, v * 80.0f - 40.0f, w * 80.0f - 40.0f, r,
                    0.3f + 0.7f * (float)((u + v) % 1.0), 0.3f + 0.7f * (float)((v + w) % 1.0), layer, mask);
        }
        return list;
    }

    internal static Row[] Pack(Shape[] shapes)
    {
        var rows = new Row[shapes.Length * 3];
        for (int i = 0; i < shapes.Length; i++)
        {
            Shape s = shapes[i];
            float p1 = s.Kind == (uint)Kind.Box2D ? s.P1 : (s.Kind == (uint)Kind.Box3D ? s.P1 : 0f);
            float p2 = s.Kind == (uint)Kind.Box3D ? s.P2 : 0f;
            rows[i * 3] = new Row(BitConverter.SingleToUInt32Bits(s.X), BitConverter.SingleToUInt32Bits(s.Y),
                BitConverter.SingleToUInt32Bits(s.Z), s.Kind);
            rows[i * 3 + 1] = new Row(BitConverter.SingleToUInt32Bits(s.P0), BitConverter.SingleToUInt32Bits(p1),
                BitConverter.SingleToUInt32Bits(p2), 0u);
            rows[i * 3 + 2] = new Row(s.Layer, s.Mask, 0u, 0u);
        }
        return rows;
    }

    internal static List<(uint, uint)> BruteForce(Shape[] shapes)
    {
        var result = new List<(uint, uint)>();
        for (int i = 0; i < shapes.Length; i++)
            for (int j = i + 1; j < shapes.Length; j++)
                if (Touches(shapes[i], shapes[j]))
                    result.Add(((uint)(32768 + i), (uint)(32768 + j)));
        return result;
    }

    private static bool Touches(Shape a, Shape b)
    {
        if ((a.Layer & b.Mask) == 0u || (b.Layer & a.Mask) == 0u) return false;
        bool a2 = a.Kind <= 1u, b2 = b.Kind <= 1u;
        if (a2 != b2) return false;
        float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        bool dim3 = !a2;
        bool aBall = a.Kind is (uint)Kind.Circle or (uint)Kind.Sphere;
        bool bBall = b.Kind is (uint)Kind.Circle or (uint)Kind.Sphere;
        if (aBall && bBall)
        {
            float dist = MathF.Sqrt(dx * dx + dy * dy + (dim3 ? dz * dz : 0f));
            return dist <= a.P0 + b.P0;
        }
        if (!aBall && !bBall)
        {
            float ax = a.P0, ay = a.P1, az = dim3 ? a.P2 : 0f;
            float bx = b.P0, by = b.P1, bz = dim3 ? b.P2 : 0f;
            return MathF.Abs(dx) <= ax + bx && MathF.Abs(dy) <= ay + by && (!dim3 || MathF.Abs(dz) <= az + bz);
        }
        Shape ball = aBall ? a : b;
        Shape box = aBall ? b : a;
        float px = ball.X - box.X, py = ball.Y - box.Y, pz = dim3 ? ball.Z - box.Z : 0f;
        float hx = box.P0, hy = box.P1, hz = dim3 ? box.P2 : 0f;
        float qx = Math.Clamp(px, -hx, hx), qy = Math.Clamp(py, -hy, hy), qz = Math.Clamp(pz, -hz, hz);
        float ex = px - qx, ey = py - qy, ez = pz - qz;
        float d2 = ex * ex + ey * ey + ez * ez;
        return d2 > 0f ? MathF.Sqrt(d2) <= ball.P0 : true;
    }
}
