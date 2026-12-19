using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Commands, prefabs and singletons' first values on the GPU (Docs/xslang/frame-lists.md §9 step 4): what a call records
/// is there for the next call, an entity is made of its prefab's parts and the call's own, and a singleton starts (and
/// starts again) at its first values.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameCommandGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        component Lane { uint index; }
        component NoteTime { uint time; }
        component Health { uint hp; }
        tag Frozen;
        relation Buff by key { uint key; uint left; }
        event Hit { Entity target; uint damage; }
        prefab Sprite { Lane(7u); }
        prefab Note : Sprite { NoteTime(5u); Frozen; }
        singleton Score { uint combo = 3u; uint table[3] = { 4u, 5u, 6u }; uint bare; }
        singleton Probe {
            uint sprites; uint notes; uint lanes; uint times; uint frozen; uint damage; uint others;
            uint hurt; uint buffs; uint gone; uint children; uint first; uint again; uint table; uint gated; uint deaths;
        }

        void Start() { See(); Break(); }
        void Frame(Probe p)
        {
            if (p.notes == 0u) { Make(); CountSprites(); CountNotes(); CountOthers(); Change(); Tell(); Buffs(); Parents(); Clear(); Gone(); Deaths(); }
            Again();
            if (p.gated == 1u) Make();
        }

        void See(Score s, Probe p) { p.first = s.combo; p.table = s.table[0] * 100u + s.table[1] * 10u + s.table[2] + s.bare; }
        void Break(Score s) { s.combo = 9u; s.bare = 9u; }
        void Again(Score s, Probe p) { if (s.bare == 9u) { s = Score {}; p.again = s.combo + s.bare; } }

        [Threads(100)] void Make(uint i)
        {
            Entity parent = cmd.Spawn(Note, Lane(i));
            Entity child;
            child = cmd.Spawn(Sprite);
            cmd.AddChild(parent, child);
            Health health;
            health.hp = i + 1u;
            cmd.Spawn(health,
                Frozen);
        }
        void CountSprites(Sprite s, Probe p) { p.sprites++; }
        void CountNotes(Note n, Probe p) { p.notes++; p.lanes += n.index; p.times += n.time; }
        void CountOthers(in Health h, Frozen, !Note, Probe p) { p.others++; p.hurt += h.hp; }

        void Change(Entity e, Note n, Probe p)
        {
            if (n.index < 10u) cmd.Emit(Hit(e, n.time + 1u)); else cmd.Remove(e, Frozen);
            if (n.index == 0u) cmd.Add(e, Buff(1u, p.frozen++ + 20u), Buff(2u, 30u), Health(1u));
        }
        void Tell(Hit h, Probe p) { p.damage += h.damage; }
        void Buffs(ref Buff b, Probe p) { p.buffs += b.left; }
        void Parents(Entity e, Note, Frozen, Probe p) { p.children += childCount(e); }
        void Clear(Entity e, Note, Frozen) { cmd.Delete(e); }
        void Gone(Entity e, Note, Probe p) { p.gone++; }
        void Deaths(Deleted d, Probe p) { p.deaths++; }
        """;

    private enum Field { Sprites, Notes, Lanes, Times, Frozen, Damage, Others, Hurt, Buffs, Gone, Children, First, Again, Table, Gated, Deaths }

    [Test]
    public void WhatACallRecordsIsThereForTheNext()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("commands.xs", Source)]), frames: 3);
        uint At(Field f) => probe[(int)f];

        Assert.That((At(Field.First), At(Field.Table)), Is.EqualTo((3u, 456u)), "first values are there before Start");
        Assert.That(At(Field.Again), Is.EqualTo(3u), "Score {} is its first values again");
        Assert.That(At(Field.Sprites), Is.EqualTo(200u), "a Note is a Sprite too");
        Assert.That(At(Field.Notes), Is.EqualTo(100u));
        Assert.That(At(Field.Lanes), Is.EqualTo(4950u), "what the spawn gives replaces the prefab's");
        Assert.That(At(Field.Times), Is.EqualTo(500u), "what it doesn't is the prefab's");
        Assert.That((At(Field.Others), At(Field.Hurt)), Is.EqualTo((100u, 5050u)), "an entity made from no prefab");
        Assert.That(At(Field.Damage), Is.EqualTo(60u));
        Assert.That(At(Field.Buffs), Is.EqualTo(50u));
        Assert.That(At(Field.Children), Is.EqualTo(10u));
        Assert.That(At(Field.Gone), Is.EqualTo(90u), "the ten still Frozen were deleted");
        Assert.That(At(Field.Deaths), Is.EqualTo(10u), "each raised Deleted");
    }

    // A literal in a system, in a helper, in a command's arguments, twice, one character long, and past ASCII.
    private const string Strings = """
        component Word { uint count; uint last; }
        singleton Probe { uint sum; uint one; uint same; uint wide; uint helper; uint made; }
        uint sum(Characters s) { uint n = 0u; for (uint i = 0u; i < s.count; i++) n = n * 10u + s.points[i] - 48u; return n; }
        uint wide() { Characters s = "é→桜"; return s.count * 100000u + s.points[2]; }
        Word word(Characters s) { Word w; w.count = s.count; w.last = s.points[s.count - 1u]; return w; }
        void Start() { Make(); }
        void Make() { cmd.Spawn(Word(word("abc").count, word("say \"z").last)); }
        void Frame() { Say(); See(); }
        void Say(Probe p) { p.sum = sum("1234"); p.one = sum("7"); p.same = sum("1234") + sum("7"); p.helper = wide(); }
        void See(in Word w, Probe p) { p.made += w.count * 1000u + w.last; }
        """;

    [Test]
    public void AStringIsItsCharacters() => Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("strings.xs", Strings)]), frames: 1),
        Is.EqualTo(new uint[] { 1234, 7, 1241, 0, 300000u + 0x685Cu, 3000u + 'z' }));
}
