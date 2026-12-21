using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Integer <c>/</c> and <c>%</c> with negative operands give on the GPU what they give in C (<see cref="SpirvRemainder"/>).</summary>
[TestFixture, NonParallelizable]
public sealed class SignedRemainderGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static readonly (int A, int B)[] Pairs = [(-4, 24), (4, -24), (-4, -3), (-25, 24), (-24, 24), (7, 3), (-2147483647, 10), (100, -7)];

    [Test]
    public void DivisionAndRemainderMatchC()
    {
        string source = $$"""
            singleton In { int a[{{Pairs.Length}}]; int b[{{Pairs.Length}}]; }
            singleton Probe { int quotient[{{Pairs.Length}}]; int remainder[{{Pairs.Length}}]; int assigned[{{Pairs.Length}}]; int vector[{{Pairs.Length}}]; int wide[{{Pairs.Length}}]; int literal; }

            void Start() { Set(); }
            void Set() { {{string.Concat(Pairs.Select((p, i) => $"In.a[{i}] = {p.A}; In.b[{i}] = {p.B}; "))}} }
            void Frame() { Work(); }
            void Work()
            {
                for (int i = 0; i < {{Pairs.Length}}; i++) {
                    int a = In.a[i], b = In.b[i], c = a;
                    c %= b;
                    Probe.quotient[i] = a / b;
                    Probe.remainder[i] = a % b;
                    Probe.assigned[i] = c;
                    Probe.vector[i] = (int3(a, a, a) % int3(b, b, b)).z;
                    Probe.wide[i] = int(int64_t(a) % int64_t(b));
                }
                Probe.literal = In.a[0] % 24;
            }
            """;

        FrameProbe.Play(SpineBackend.CompileFrames([("remainder.xs", source)]), world =>
        {
            int[] seen = [.. world.Run(3).Select(word => (int)word)];
            int[] Column(int k) => seen[(k * Pairs.Length)..((k + 1) * Pairs.Length)];
            int[] remainders = [.. Pairs.Select(p => p.A % p.B)];
            Assert.That(Column(0), Is.EqualTo(Pairs.Select(p => p.A / p.B).ToArray()), "a / b");
            Assert.That(Column(1), Is.EqualTo(remainders), "a % b");
            Assert.That(Column(2), Is.EqualTo(remainders), "a %= b");
            Assert.That(Column(3), Is.EqualTo(remainders), "int3");
            Assert.That(Column(4), Is.EqualTo(remainders), "int64");
            Assert.That(seen[5 * Pairs.Length], Is.EqualTo(-4), "a % 24");
        });
    }
}
