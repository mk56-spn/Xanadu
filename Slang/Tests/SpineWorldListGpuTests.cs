using System.Linq;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The world listed for the IDE's WORLD tree (<see cref="SpineWorldList"/>): an IDE build lists every living entity, its
/// tree parent and place among its siblings and what it has, only in a frame the host asks for it.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineWorldListGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // A root r with children a then b; a has a Speck, b is Odd; d is spawned and despawned, so it isn't listed.
    private const string Source = """
        component Speck { float2 at; }
        tag Odd;
        outbox uint4 ids[1];

        system setup once {
            list uint built[4];
            if (built[0] == 0u) {
                built[0] = 1u;
                let r = spawn;
                let a = spawn;
                let b = spawn;
                let d = spawn;
                add Speck(at: float2(1.0, 2.0)) to a;
                add Odd to b;
                add child a to r;
                add child b to r;
                despawn d;
                built[1] = r.id;
                built[2] = a.id;
                built[3] = b.id;
            }
            ids[0] = uint4(built[1], built[2], built[3], 0u);
        }
        """;

    [Test]
    public void AnAskedFrameListsTheLivingWithTheirTreeAndKinds()
    {
        SpinePlan plan = SpineBackend.Compile([("list.xs", Source)], guardLoops: true);
        Assert.That(SpineWorldList.In(plan), Is.True, "an IDE build lists its world");
        Assert.That(SpineWorldList.In(SpineBackend.Compile([("list.xs", Source)])), Is.False, "a game build doesn't");
        GpuSpine.Require().Run(device =>
        {
            ISpineWorld world = SpineWorlds.Create(device);
            using Texture target = Texture.Create2D(device, "spine:list-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            try
            {
                world.Load(plan);
                var rows = new OutboxId<uint>(SpineWorldList.Rows);
                var ids = new OutboxId<uint>("ids");
                world.Bridge.ReadOutbox(rows);
                world.Bridge.ReadOutbox(ids);
                long run = 0;
                void Frame(uint ask)
                {
                    world.Bridge.SetScalar(SpineWorldList.Ask, in ask);
                    CommandBuffer commands = device.AcquireCommandBuffer();
                    world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                    device.WaitForFence(device.SubmitAndAcquireFence(commands));
                    world.Listen(run++);
                }
                Frame(0);
                Frame(0);
                Assert.That(SpineWorldList.Read(plan, world.Bridge.ReadOutbox(rows), 7), Is.Null, "nothing listed unasked");
                Frame(7);
                uint[] made = world.Bridge.ReadOutbox(ids).ToArray();
                SpineListing listing = SpineWorldList.Read(plan, world.Bridge.ReadOutbox(rows), 7)!;
                Assert.That(listing, Is.Not.Null);
                (uint r, uint a, uint b) = (made[0], made[1], made[2]);
                SpineListed root = listing.Entities.Single(e => e.Id == r);
                SpineListed first = listing.Entities.Single(e => e.Id == a);
                SpineListed second = listing.Entities.Single(e => e.Id == b);
                Assert.That(listing.Entities.Count(e => e.Id >= r), Is.EqualTo(3), "the despawned one isn't listed");
                Assert.That(listing.Total, Is.EqualTo(listing.Entities.Count));
                Assert.That(root.Parent, Is.Null);
                Assert.That((first.Parent, second.Parent), Is.EqualTo(((uint?)r, (uint?)r)));
                Assert.That(first.Place, Is.LessThan(second.Place), "siblings keep their order");
                Assert.That(first.Components, Does.Contain("Speck"));
                Assert.That(second.Tags, Is.EqualTo(new[] { "Odd" }));
                Assert.That(root.Components, Does.Not.Contain("Speck"));
            }
            finally
            {
                world.Dispose();
            }
            return 0;
        });
    }
}
