using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Pool buffers grow dynamically on GPU request (<c>ensure(n)</c>) while preserving existing rows in every slot.</summary>
[TestFixture, NonParallelizable]
public sealed class SpineBufferGrowGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string SingleSlotSource = """
        pool Buffer items { type: uint, rows: 2 }
        singleton Probe { uint rows; uint sum; uint kept0; uint kept1; }

        void Frame() { Grow(); }

        [Threads(1)] void Grow(uint i)
        {
            if (frameIndex == 0u)
            {
                items[0] = 100u;
                items[1] = 200u;
            }
            if (items.rows < 10u)
            {
                items.ensure(10u);
            }
            else
            {
                for (uint k = 2u; k < 10u; k++)
                    items[k] = k + 1u;
                uint total = 0u;
                for (uint k = 0u; k < 10u; k++)
                    total += items[k];
                Probe.sum = total;
            }
            Probe.rows = items.rows;
            Probe.kept0 = items[0];
            Probe.kept1 = items[1];
        }
        """;

    private const string MultiSlotSource = """
        pool Buffer lanes[2] { type: uint, rows: 2 }
        singleton Probe { uint rows; uint s0a; uint s0b; uint s1a; uint s1b; uint sum; }

        void Frame() { Grow(); }

        [Threads(1)] void Grow(uint i)
        {
            if (frameIndex == 0u)
            {
                lanes.slot(0)[0] = 11u;
                lanes.slot(0)[1] = 22u;
                lanes.slot(1)[0] = 33u;
                lanes.slot(1)[1] = 44u;
            }
            if (lanes.rows < 6u)
            {
                lanes.ensure(6u);
            }
            else
            {
                lanes.slot(0)[5] = 55u;
                lanes.slot(1)[5] = 66u;
                Probe.sum = lanes.slot(0)[0] + lanes.slot(0)[1] + lanes.slot(0)[5]
                          + lanes.slot(1)[0] + lanes.slot(1)[1] + lanes.slot(1)[5];
            }
            Probe.rows = lanes.rows;
            Probe.s0a = lanes.slot(0)[0];
            Probe.s0b = lanes.slot(0)[1];
            Probe.s1a = lanes.slot(1)[0];
            Probe.s1b = lanes.slot(1)[1];
        }
        """;

    [Test]
    public void ASingleSlotPoolBufferGrowsAndPreservesExistingRows() =>
        FrameProbe.Play(SpineBackend.CompileFrames([("grow_buf_single.xs", SingleSlotSource)]), world =>
        {
            uint[] p = world.Run(12);

            Assert.That(p[0], Is.GreaterThanOrEqualTo(10u), "live rows grew to at least 10");
            Assert.That(p[2], Is.EqualTo(100u), "row 0 preserved across growth");
            Assert.That(p[3], Is.EqualTo(200u), "row 1 preserved across growth");
            // 100 + 200 + (3+4+5+6+7+8+9+10) = 352
            Assert.That(p[1], Is.EqualTo(352u), "all 10 rows readable after growth");
        });

    [Test]
    public void AMultiSlotPoolBufferGrowsAndPreservesEverySlot() =>
        FrameProbe.Play(SpineBackend.CompileFrames([("grow_buf_multi.xs", MultiSlotSource)]), world =>
        {
            uint[] p = world.Run(12);

            Assert.That(p[0], Is.GreaterThanOrEqualTo(6u), "live rows grew to at least 6");
            Assert.That(p[1], Is.EqualTo(11u), "slot 0 row 0 preserved");
            Assert.That(p[2], Is.EqualTo(22u), "slot 0 row 1 preserved");
            Assert.That(p[3], Is.EqualTo(33u), "slot 1 row 0 preserved");
            Assert.That(p[4], Is.EqualTo(44u), "slot 1 row 1 preserved");
            // 11 + 22 + 55 + 33 + 44 + 66 = 231
            Assert.That(p[5], Is.EqualTo(231u), "new rows written into grown slots");
        });
}
