using System.Linq;
using NUnit.Framework;
using Xanadu.Serialisation.Shaders;
using Xanadu.Slang;

namespace Xanadu.Tests.Shaders;

/// <summary>Shader data files (<c>.xsd</c>): rows written are the rows read, and a file that lies about its size is refused.</summary>
[TestFixture]
public sealed class ShaderDataBinaryTests
{
    [Test]
    public void RowsRoundTrip()
    {
        byte[] bytes = [.. Enumerable.Range(0, 48).Select(i => (byte)i)];
        ShaderDataRows read = ShaderDataBinary.Read(ShaderDataBinary.Write(new ShaderDataRows("Point", 16, bytes)));
        Assert.That(read.Type, Is.EqualTo("Point"));
        Assert.That(read.Stride, Is.EqualTo(16));
        Assert.That(read.Rows, Is.EqualTo(3));
        Assert.That(read.Bytes, Is.EqualTo(bytes));
    }

    [Test]
    public void ATruncatedFileIsRefused()
    {
        byte[] file = ShaderDataBinary.Write(new ShaderDataRows("float4", 16, new byte[64]));
        Assert.That(() => ShaderDataBinary.Read(file[..^4]), Throws.InstanceOf<ShaderDataFormatException>());
        Assert.That(() => ShaderDataBinary.Read("nope"u8), Throws.InstanceOf<ShaderDataFormatException>());
    }
}
