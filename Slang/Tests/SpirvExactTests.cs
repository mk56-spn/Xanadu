using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Programs a step runs leave the driver no choice in how they round (<see cref="SpirvExact"/>).</summary>
[TestFixture]
public sealed class SpirvExactTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Turning = """
        singleton Probe { float3 at; float far; float3 way; float along; float3 turned; float mixed; }
        void {0}() { Turn(); }
        void Turn()
        {
            float3 a = float3(time + 1, time + 2, 3), b = float3(2, -time, 1);
            float3x3 m = float3x3(a, b, cross(a, b));
            Probe.at = cross(a, b) * 0.5 + a;
            Probe.far = length(a - b) + distance(a, b);
            Probe.way = normalize(a);
            Probe.along = dot(a, b);
            Probe.turned = mul(a, m) + mul(m, b);
            Probe.mixed = lerp(a.x, b.x, a.y);
        }
        {1}
        """;

    private static byte[] Code(string list) => SpineBackend.CompileFrames([("exact.xs", Turning.Replace("{0}", list).Replace("{1}", list == "Frame" ? "" : "void Frame() { }"))])
        .Doll1Steps.Single(s => s.Label.Contains("Turn")).Shader.Spirv;

    /// <summary>The float operations a program leaves to the driver: unmarked, or made of several.</summary>
    private static int Free(byte[] code)
    {
        uint[] words = MemoryMarshal.Cast<byte, uint>(code.AsSpan()).ToArray();
        var marked = new HashSet<uint>();
        int free = 0;
        for (int i = 5; i < words.Length; i += (int)(words[i] >> 16))
        {
            int opcode = (int)(words[i] & 0xFFFF);
            if (opcode == 71 && words[i + 2] == 42)
                marked.Add(words[i + 1]);
            bool whole = opcode is 127 or 129 or 131 or 133 or 136 or 142;
            if (whole && !marked.Contains(words[i + 2]) || opcode is >= 144 and <= 148 || opcode == 12 && words[i + 4] is 46 or 66 or 67 or 68 or 69)
                free++;
        }
        return free;
    }

    [Test]
    public void AStepsFloatOperationsAreEachOneOfTheirOwn()
    {
        Assert.That(Free(Code("FixedStep")), Is.Zero);
        Assert.That(Free(Code("Frame")), Is.GreaterThan(5), "a frame's are the driver's to join");
    }

    [Test]
    public void WhatIsWrittenOutComesToTheSame()
    {
        float[] frame = Values("Frame"), step = Values("FixedStep");
        Assert.That(step, Is.EqualTo(frame).Within(0.0005f));
        Assert.That(step.Any(v => v != 0f));
    }

    private static float[] Values(string list)
    {
        uint[] seen = FrameProbe.Run(SpineBackend.CompileFrames([("exact.xs", Turning.Replace("{0}", list).Replace("{1}", list == "Frame" ? "" : "void Frame() { }").Replace("time", "0.25"))]), 3);
        return MemoryMarshal.Cast<uint, float>(seen).ToArray();
    }
}
