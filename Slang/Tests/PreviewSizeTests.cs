using NUnit.Framework;
using Xanadu.Slang;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class PreviewSizeTests
{
    [Test]
    public void ParsesSquareAndRectangularSizeAttributes()
    {
        Assert.That(PreviewSize.Of("[Target(64)]\nfloat4 shade(ItemInput i) { return 0; }"), Is.EqualTo((64, 64)));
        Assert.That(PreviewSize.Of("[Target(256, 64)] float4 shade(ItemInput i) { return 0; }"), Is.EqualTo((256, 64)));
        Assert.That(PreviewSize.Of("// [Target(32)]\nfloat4 shade(ItemInput i) { return 0; }"), Is.Null);
        Assert.That(PreviewSize.Of("float4 shade(ItemInput i) { return 0; }"), Is.Null);
    }

    [Test]
    public void FitCentersAspectRatioInsideBox()
    {
        Rect2 box = new(new Vector2(100, 50), new Vector2(640, 360));
        Rect2 fitted = PreviewSize.Fit(box, 64, 64);
        Assert.That(fitted.Size.X, Is.EqualTo(360f).Within(1e-3f));
        Assert.That(fitted.Size.Y, Is.EqualTo(360f).Within(1e-3f));
        Assert.That(fitted.Position.X, Is.EqualTo(240f).Within(1e-3f));
        Assert.That(fitted.Position.Y, Is.EqualTo(50f).Within(1e-3f));
    }
}
