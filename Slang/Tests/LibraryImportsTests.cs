using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public class LibraryImportsTests
{
    [SetUp]
    public void UseTheLibrary() => SlangShaders.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ANameReportsWhichLibraryToImport()
    {
        Assert.That(LibraryImports.Declaring("Rect"), Is.EqualTo("ui"));
        Assert.That(LibraryImports.Declaring("Circle"), Is.EqualTo("xanadu"));
    }

    [Test]
    public void AUiBodySeesNoDrawingNames()
    {
        const string source = """
            import ui;
            struct Box { float2 size; };
            float4 shade(ItemInput i)
            {
                Box mine = { float2(4) };
                Rect r = Rect(0, 0, mine.size.x, mine.size.y);
                return float4(r.coverage(i.pixel), cursor.over(r) ? 1 : 0, 0, 1);
            }
            """;

        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("test", source));
    }

    [Test]
    public void BothLibrariesKeepTheirOverApart()
    {
        const string source = """
            import ui;
            import xanadu;
            float4 shade(ItemInput i)
            {
                bool held = cursor.over(Rect(0, 0, 10, 10));
                return colours.gold.over(float3(0.5)) * (held ? 1.0 : 0.5);
            }
            """;

        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("test", source));
    }
}
