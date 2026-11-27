using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Model.Playfields;

/// <summary>The one shape every shaded item look is drawn on: a quad its shader fills.</summary>
public static class ItemLooks
{
    /// <summary>A quad <paramref name="half"/> either way of its origin (or 0..1 both ways), shaded.</summary>
    public static Xif Quad(string name, string shader, float half, Dictionary<string, float[]> values, bool centred = true)
    {
        float low = centred ? -half : 0f, high = centred ? half : 1f;
        return new Xif
        {
            Name = name,
            Modules =
            {
                new XifGeometry
                {
                    Polygons =
                    {
                        new XifPolygon
                        {
                            Fill = Colors.White,
                            Kind = XifShapeKind.Quad,
                            Points = [new(low, low), new(high, low), new(high, high), new(low, high)],
                        },
                    },
                },
                new XifShader { Shader = XifShaderRef.OfCommon(shader), Params = values },
            },
        };
    }
}
