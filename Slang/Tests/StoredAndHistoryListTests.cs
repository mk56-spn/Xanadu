using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>resource T name;</c> (one kept value, used by its plain name) and <c>[History(list)] list T name;</c> (a list's last frame).</summary>
[TestFixture]
public sealed class StoredAndHistoryListTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("stored", ShaderStack.Compose("stored", [new StackFile("graph.xs", source)]));

    private const string Graph = """
        import xanadu;

        struct Book { uint written; uint parity; float owed[4]; };

        resource Book book;
        list float field[64];
        [History(field)] list float before;

        system spread each i < 64 reads before writes book, field
        {
            if (i == 0)
                book.parity = 1 - book.parity;
            uint slot;
            InterlockedAdd(book.written, 1, slot);
            book.owed[i % 4] += 0.5;
            field[i] = before[i] * 0.9 + float(slot);
        }
        """;

    [Test]
    public void AResourceIsOneRowUsedByName()
    {
        StackBuild build = Compile(Graph).Build!.Shape;

        BuildBuffer book = build.Buffers.Single(buffer => buffer.Name == "book");
        Assert.That(book.Stored, Is.True);
        Assert.That(book.Count, Is.EqualTo(1));
        Assert.That(book.Type, Is.EqualTo("Book"));
    }

    [Test]
    public void AHistoryIsItsListsOtherHalf()
    {
        CompiledBuild built = Compile(Graph).Build!;
        int field = built.Shape.Buffers.ToList().FindIndex(buffer => buffer.Name == "field");
        int before = built.Shape.Buffers.ToList().FindIndex(buffer => buffer.Name == "before");

        Assert.That(built.Shape.Buffers[before].Source, Is.EqualTo(field));
        Assert.That(built.Bytes[before], Is.EqualTo(built.Bytes[field]));
    }

    [TestCase("[History(nothing)] list float before;")]
    [TestCase("[History(field)] list uint before;")]
    [TestCase("[History(book)] list Book before;")]
    [TestCase("[History(field)] list float before; [History(field)] list float again;")]
    public void AWrongHistoryIsRefused(string declared) =>
        Assert.That(() => Compile(Graph.Replace("[History(field)] list float before;", declared)), Throws.Exception);
}
