using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>
/// What a cloth is built from, worked out once per shape from the rest pose and handed to the GPU, which simulates it:
/// its points at rest, which are pinned (and where on their bones), which are tethered, the links between them and the
/// triangles that may not fold. Seen side-on a skirt is a tube, so down the sheet links hold their length, but across
/// it they only stop it bunching up, and it can open out as wide as the legs inside it need.
/// </summary>
public sealed class RigClothShape
{
    /// <summary>The least share of its rest area a triangle of the mesh is let shrink to before it is pushed open.</summary>
    private const float KeptArea = 0.25f;

    /// <summary>A rest distance between two points and how hard it is held: negative for a bend link, scaled by the stiffness.</summary>
    public readonly record struct Link(int A, int B, float Rest, float Strength, bool Slack);

    /// <summary>A point held to its spot on a bone: <see cref="Offset"/> in the bone's space; <see cref="Tether"/> is its index in the cloth's tethers.</summary>
    public readonly record struct Hold(int Point, int Bone, Vector2 Offset, int Tether = -1);

    public required Vector2[] Rest { get; init; }
    public required bool[] Pinned { get; init; }
    public required Link[] Links { get; init; }

    /// <summary>Three point indices a triangle, and each triangle's least area.</summary>
    public required int[] Triangles { get; init; }
    public required float[] LeastArea { get; init; }
    public required Hold[] Pins { get; init; }
    public required Hold[] Tethers { get; init; }

    public static RigClothShape Of(RigPackage package, RigCloth cloth)
    {
        Transform2D[] rest = RigRig.WorldBones(package, RigClothLayout.RestPose(package));
        Vector2[] points = RigClothLayout.RestPoints(package, cloth, rest);
        var pinned = new bool[points.Length];

        var pins = new List<Hold>();
        foreach (RigClothPin pin in cloth.Pins)
        {
            int bone = RigRig.FindBone(package, pin.BoneId);
            if (bone < 0 || bone >= rest.Length || !On(cloth, pin.Column, pin.Row))
                continue;
            int point = cloth.Index(pin.Column, pin.Row);
            pins.Add(new Hold(point, bone, rest[bone].AffineInverse() * points[point]));
            pinned[point] = true;
        }

        var tethers = new List<Hold>();
        for (int t = 0; t < cloth.Tethers.Count; t++)
        {
            RigClothTether tether = cloth.Tethers[t];
            int bone = RigRig.FindBone(package, tether.BoneId);
            if (bone < 0 || bone >= rest.Length || !On(cloth, tether.Column, tether.Row))
                continue;
            int point = cloth.Index(tether.Column, tether.Row);
            if (!pinned[point])
                tethers.Add(new Hold(point, bone, rest[bone].AffineInverse() * points[point], t));
        }

        int[] triangles = RigClothLayout.Triangles(cloth.Columns, cloth.Rows);
        var least = new float[triangles.Length / 3];
        for (int t = 0; t < least.Length; t++)
        {
            Vector2 a = points[triangles[t * 3]], b = points[triangles[t * 3 + 1]], c = points[triangles[t * 3 + 2]];
            least[t] = 0.5f * (b - a).Cross(c - a) * KeptArea;
        }

        return new RigClothShape
        {
            Rest = points, Pinned = pinned, Links = LinksOf(cloth, points), Triangles = triangles, LeastArea = least,
            Pins = [.. pins], Tethers = [.. tethers],
        };
    }

    /// <summary>Everything that decides the grid and its rest distances; a change builds the cloth again.</summary>
    public static int Hash(RigPackage package, RigCloth cloth)
    {
        var hash = new HashCode();
        hash.Add(cloth.Id);
        hash.Add(cloth.BoneId);
        hash.Add(cloth.Offset);
        hash.Add(cloth.Columns);
        hash.Add(cloth.Rows);
        hash.Add(cloth.TopWidth);
        hash.Add(cloth.HemWidth);
        hash.Add(cloth.Length);
        foreach (RigClothPin pin in cloth.Pins)
        {
            hash.Add(pin.Column);
            hash.Add(pin.Row);
            hash.Add(pin.BoneId);
        }
        foreach (RigClothTether tether in cloth.Tethers)
        {
            hash.Add(tether.Column);
            hash.Add(tether.Row);
            hash.Add(tether.BoneId);
        }
        foreach (RigBone bone in package.Skeleton.Bones)
            hash.Add(bone.Rest);
        return hash.ToHashCode();
    }

    private static bool On(RigCloth cloth, int column, int row) =>
        column >= 0 && column < cloth.Columns && row >= 0 && row < cloth.Rows;

    /// <summary>
    /// The links: neighbours down at full strength, neighbours across and the two diagonals of each cell as slack
    /// links that stop it bunching or shearing but let it open out, and every second point across and down as bend
    /// links, whose strength is the stiffness (stored negative).
    /// </summary>
    private static Link[] LinksOf(RigCloth cloth, Vector2[] points)
    {
        var links = new List<Link>();
        void Add(int column, int row, int toColumn, int toRow, float strength, bool slack = true)
        {
            if (toColumn < 0 || toColumn >= cloth.Columns || toRow >= cloth.Rows)
                return;
            int a = cloth.Index(column, row), b = cloth.Index(toColumn, toRow);
            links.Add(new Link(a, b, points[a].DistanceTo(points[b]), strength, slack));
        }

        for (int row = 0; row < cloth.Rows; row++)
        {
            for (int column = 0; column < cloth.Columns; column++)
            {
                Add(column, row, column + 1, row, 1f);
                Add(column, row, column, row + 1, 1f, slack: false);
                Add(column, row, column + 1, row + 1, 0.7f);
                Add(column, row, column - 1, row + 1, 0.7f);
                Add(column, row, column + 2, row, -0.5f);
                Add(column, row, column, row + 2, -0.5f, slack: false);
            }
        }
        return [.. links];
    }
}
