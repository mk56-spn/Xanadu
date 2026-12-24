using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The host side of the scene protocol in tests: frames, chunked saves asked for word offset by word offset, chunked
/// loads streamed into the inbox, and the ask outbox read back. The same protocol <c>SceneHostSession</c> runs in the
/// IDE and game.
/// </summary>
internal static class SpineSceneTestHost
{
    public static readonly InboxId<uint> SceneIn = new(SpineScene.Inbox);
    public static readonly OutboxId<uint> SceneOut = new(SpineScene.Outbox);
    public static readonly OutboxId<uint> RequestOut = new(SpineScene.RequestOutbox);

    public static Texture Target(GraphicsDevice device) => Texture.Create2D(device, "spine:scene-test-target", 64, 64,
        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);

    /// <summary>Writes <paramref name="inbox"/> (when given), runs one frame, waits for it and drains what came back.</summary>
    public static void Frame(GraphicsDevice device, ISpineWorld world, Texture target, ref long run, uint[]? inbox = null)
    {
        if (inbox is { } words)
            words.AsSpan().CopyTo(world.Bridge.WriteInbox(SceneIn, words.Length));
        CommandBuffer commands = device.AcquireCommandBuffer();
        world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run * 0.016f, 0.016f, 0f));
        Fence fence = device.SubmitAndAcquireFence(commands);
        device.WaitForFence(fence);
        device.ReleaseFence(fence);
        run++;
        world.Listen(run - 1);
    }

    /// <summary>The newest response in the scene outbox; null when it holds none.</summary>
    public static SpineScene.Response? Response(ISpineWorld world) => SpineScene.ResponseOf(world.Bridge.ReadOutbox(SceneOut));

    /// <summary>Saves scene <paramref name="sceneId"/>: starts it once and collects the chunks the GPU streams a frame each.</summary>
    public static (uint[]? Words, SpineScene.Response? Error, int Chunks) Save(GraphicsDevice device, ISpineWorld world, Texture target, ref long run, uint number, uint sceneId)
    {
        world.Bridge.ReadOutbox(SceneOut);
        world.Bridge.ReadOutbox(RequestOut);
        uint capacity = 64;
        uint offset = 0;
        List<uint> file = [];
        int chunks = 0;
        bool started = false;
        uint? seek = null;
        for (int guard = 0; guard < 100000; guard++)
        {
            uint[]? message = null;
            if (!started)
            {
                message = SpineScene.RequestSave(number, sceneId, capacity);
                started = true;
            }
            else if (seek is { } missed)
            {
                message = SpineScene.RequestSaveSeek(number, missed);
                seek = null;
            }
            Frame(device, world, target, ref run, message);
            SpineScene.Response? got = Response(world);
            if (got is not { } r || r.Number != number)
                continue;
            if (r.NeedsScratch)
            {
                capacity = r.A;
                world.ReserveSceneScratch((int)capacity);
                started = false;
                offset = 0;
                file.Clear();
                chunks = 0;
                continue;
            }
            if (r.IsError)
                return (null, r, chunks);
            if (r.A > SpineScene.MaxFileWords || r.C == 0u || r.C > SpineScene.ChunkWords)
                throw new InvalidOperationException($"bad save chunk: total {r.A}, count {r.C}");
            if (r.B < offset)
                continue;
            if (r.B > offset)
            {
                seek = offset;
                continue;
            }
            if (file.Count < r.A)
                file.AddRange(new uint[r.A - file.Count]);
            ReadOnlySpan<uint> outWords = world.Bridge.ReadOutbox(SceneOut);
            for (int k = 0; k < (int)r.C; k++)
                file[(int)(r.B + (uint)k)] = outWords[SpineScene.ResponseHeaderWords + k];
            chunks++;
            offset = r.B + r.C;
            if (offset >= r.A)
                return (file.ToArray(), null, chunks);
        }
        throw new InvalidOperationException("scene save didn't finish");
    }

    /// <summary>Loads or instances <paramref name="words"/> in chunks of at most <paramref name="chunkSize"/> words; the final response.</summary>
    public static SpineScene.Response Load(GraphicsDevice device, ISpineWorld world, Texture target, ref long run, uint number, uint op,
        uint sceneId, uint parent, uint[] words, int chunkSize = 65536)
    {
        world.Bridge.ReadOutbox(SceneOut);
        world.Bridge.ReadOutbox(RequestOut);
        long need = SpineScene.LoadScratchWords(words.Length);
        uint capacity = (uint)Math.Max(64L, need);
        world.ReserveSceneScratch((int)capacity);
        int offset = 0;
        int first = Math.Min(chunkSize, words.Length);
        Frame(device, world, target, ref run, SpineScene.RequestLoad(number, op, sceneId, parent, (uint)words.Length, capacity, words.AsSpan(0, first)));
        offset = first;
        for (int guard = 0; guard < 100000; guard++)
        {
            SpineScene.Response? got = Response(world);
            if (got is { } r && r.Number == number)
            {
                if (r.NeedsScratch)
                {
                    capacity = r.A;
                    world.ReserveSceneScratch((int)capacity);
                    offset = 0;
                    Frame(device, world, target, ref run, SpineScene.RequestLoad(number, op, sceneId, parent, (uint)words.Length, capacity, words.AsSpan(0, 0)));
                    throw new InvalidOperationException("load asked for more scratch after the host reserved enough");
                }
                return r;
            }
            uint[]? next = null;
            if (offset < words.Length)
            {
                int n = Math.Min(chunkSize, words.Length - offset);
                next = SpineScene.RequestChunk(number, (uint)offset, words.AsSpan(offset, n));
                offset += n;
            }
            Frame(device, world, target, ref run, next);
        }
        throw new InvalidOperationException("scene load didn't finish");
    }

    /// <summary>Sends one inbox message and waits for its response, for raw protocol tests.</summary>
    public static SpineScene.Response Send(GraphicsDevice device, ISpineWorld world, Texture target, ref long run, uint[] inbox, uint number)
    {
        world.Bridge.ReadOutbox(SceneOut);
        world.Bridge.ReadOutbox(RequestOut);
        Frame(device, world, target, ref run, inbox);
        for (int guard = 0; guard < 1000; guard++)
        {
            SpineScene.Response? got = Response(world);
            if (got is { } r && r.Number == number)
                return r;
            Frame(device, world, target, ref run);
        }
        throw new InvalidOperationException($"no response for {number}");
    }
}
