using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary><c>pool Buffer … { bytes: "path" }</c>: a uint buffer filled with an asset file's raw bytes.</summary>
[TestFixture]
public sealed class SpineBufferBytesTests
{
    [Test]
    public void BytesNamesTheAssetFile()
    {
        CompileResult res = Compile("""pool Buffer fontSans[1] { type: uint, rows: 262144, bytes: "Fonts/SourceSans3-Variable.ttf" };""");
        Assert.That(res.Success, Is.True, string.Join("\n", res.Problems));
        SpineBufferPool pool = res.Ir!.BufferPools[0];
        Assert.That(pool.Asset, Is.EqualTo("Fonts/SourceSans3-Variable.ttf"));
        Assert.That(pool.File, Is.Null);
        Assert.That(pool.Rows, Is.EqualTo("262144"));
    }

    [Test]
    public void BytesNeedsUintRows()
    {
        XsError error = Problem("""pool Buffer font[1] { type: float, rows: 16, bytes: "Fonts/a.ttf" };""");
        Assert.That(error.Message, Does.Contain("bytes fills a buffer of uint rows"));
    }

    [Test]
    public void FileAndBytesTogetherIsAnError()
    {
        XsError error = Problem("""pool Buffer font[1] { type: uint, rows: 16, file: "tests/font", bytes: "Fonts/a.ttf" };""");
        Assert.That(error.Message, Does.Contain("file and bytes both fill it"));
    }

    private static XsError Problem(string pool) => Compile(pool).Problems.Single();

    private static CompileResult Compile(string pool) =>
        FrameCompiler.CompileFrontEnd([("world.xs", pool + "\ncomponent Box { float2 size; }\n")], []);
}
