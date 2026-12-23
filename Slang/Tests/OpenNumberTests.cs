using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>What is written into a program after it is compiled: its open numbers (<see cref="SpirvConstants"/>) and its table's length (<see cref="SpirvBlockLength"/>).</summary>
public class OpenNumberTests
{
    private const uint Uint = 2, Int = 3, IAdd = 128, IMul = 132, SDiv = 135;

    [Test]
    public void ASettledNumberIsAPlainOneAndSoIsWhatIsWorkedOutFromIt()
    {
        List<uint[]> code = Settled([
            Op(71, 10, 1, 77), Op(71, 11, 1, 78),            // SpecId 77 and 78
            Op(21, Uint, 32, 0), Op(21, Int, 32, 1),
            Op(50, Uint, 10, 1), Op(50, Int, 11, 1),
            Op(43, Uint, 12, 4), Op(43, Int, 13, 2),
            Op(52, Uint, 14, IMul, 10, 12),
            Op(52, Int, 15, SDiv, 11, 13),
            Op(54, 1, 20, 0, 9), Op(IAdd, Uint, 21, 14, 12), Op(62, 30, 21)], new() { [77] = 5, [78] = unchecked((uint)-7) });

        Assert.That(Value(code, 10), Is.EqualTo(5));
        Assert.That(Value(code, 14), Is.EqualTo(20));
        Assert.That((int)Value(code, 15), Is.EqualTo(-3));
        Assert.That(Value(code, 21), Is.EqualTo(24), "worked out in the body too");
        Assert.That(code.Select(o => o[0] & 0xFFFF), Has.None.AnyOf(71u, 50u, 52u, IAdd));
    }

    [Test]
    public void WhatHangsOnMoreThanSettledNumbersStaysInTheBody()
    {
        List<uint[]> code = Settled([
            Op(71, 10, 1, 77), Op(21, Uint, 32, 0), Op(50, Uint, 10, 1),
            Op(54, 1, 20, 0, 9), Op(61, Uint, 21, 40), Op(IAdd, Uint, 22, 21, 10)], new() { [77] = 5 });

        Assert.That(code[^1], Is.EqualTo(Op(IAdd, Uint, 22, 21, 10)));
        Assert.That(Value(code, 10), Is.EqualTo(5));
    }

    [Test]
    public void OnlyTheBlockAtTheBindingGetsItsLength()
    {
        byte[] made = SpirvBlockLength.Set(Bytes([
            Op(71, 30, 33, 3), Op(71, 31, 33, 0),            // two blocks, at bindings 3 and 0
            Op(21, Uint, 32, 0), Op(43, Uint, 5, 256),
            Op(28, 6, Uint, 5), Op(30, 7, 6), Op(32, 8, 2, 7), Op(59, 8, 30, 2),
            Op(28, 16, Uint, 5), Op(30, 17, 16), Op(32, 18, 2, 17), Op(59, 18, 31, 2)]), 3, 7);

        List<uint[]> code = Read(made);
        uint Length(uint array) => Value(code, code.Single(o => (o[0] & 0xFFFF) == 28 && o[1] == array)[3]);
        Assert.That((Length(6), Length(16)), Is.EqualTo((7u, 256u)));
    }

    private static List<uint[]> Settled(uint[][] code, Dictionary<uint, ulong> values) => Read(SpirvConstants.Settle(Bytes(code), values));

    /// <summary>The plain constant <paramref name="id"/>'s value.</summary>
    private static uint Value(List<uint[]> code, uint id) => code.Single(o => (o[0] & 0xFFFF) == 43 && o[2] == id)[3];

    private static uint[] Op(uint code, params uint[] arguments) => [(uint)(arguments.Length + 1) << 16 | code, .. arguments];

    private static byte[] Bytes(uint[][] code) => MemoryMarshal.AsBytes<uint>([0x07230203, 0x00010500, 0, 100, 0, .. code.SelectMany(o => o)]).ToArray();

    private static List<uint[]> Read(byte[] program)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(program);
        var code = new List<uint[]>();
        for (int i = 5; i < words.Length; i += (int)(words[i] >> 16))
            code.Add(words.Slice(i, (int)(words[i] >> 16)).ToArray());
        return code;
    }
}
