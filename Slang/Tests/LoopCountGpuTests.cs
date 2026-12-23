using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Loops run as many turns as they say with their counts hidden from the driver (<see cref="SpirvLoopCounts"/>).</summary>
[TestFixture]
public sealed class LoopCountGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void LoopsRunTheirTurns()
    {
        const string Source = """
            singleton Probe { uint below; uint upTo; uint down; uint stepped; int signedTurns; uint left; uint nested; uint few; }

            void Start() { }
            void Frame() { Work(); }
            void Work()
            {
                uint below = 0, upTo = 0, down = 0, stepped = 0, left = 0, nested = 0, few = 0;
                int signedTurns = 0;
                for (uint i = 0; i < 16; i++) below += i;
                for (uint i = 0; i <= 16; i++) upTo++;
                for (int i = 40; i > 10; i--) down++;
                for (uint i = 0; i < 100; i += 7) stepped++;
                for (int i = -5; i < 12; i++) signedTurns += i;
                for (uint i = 0; i < 64; i++) { if (i == 20) break; left++; }
                for (uint i = 0; i < 12; i++) for (uint k = 0; k < 10; k++) nested++;
                for (uint i = 0; i < 4; i++) few++;
                Probe.below = below; Probe.upTo = upTo; Probe.down = down; Probe.stepped = stepped;
                Probe.signedTurns = signedTurns; Probe.left = left; Probe.nested = nested; Probe.few = few;
            }
            """;

        FrameProbe.Play(SpineBackend.CompileFrames([("loops.xs", Source)]), world =>
            Assert.That(world.Run(2).Select(word => (int)word).Take(8), Is.EqualTo(new[] { 120, 17, 30, 15, 51, 20, 120, 4 })));
    }
}
