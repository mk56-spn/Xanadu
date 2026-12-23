using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Commands, prefabs and singletons' first values on the GPU (Docs/xslang/frame-lists.md §5.5): what a call records
/// is there for the next call, an entity is made of its prefab's parts and the call's own, and a singleton starts (and
/// starts again) at its first values.
/// </summary>
[TestFixture]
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
        void Frame()
        {
            if (Probe.notes == 0u) { Make(); CountSprites(); CountNotes(); CountOthers(); Change(); Tell(); Buffs(); Parents(); Clear(); Gone(); Deaths(); }
            Again();
            if (Probe.gated == 1u) Make();
        }

        void See() { Probe.first = Score.combo; Probe.table = Score.table[0] * 100u + Score.table[1] * 10u + Score.table[2] + Score.bare; }
        void Break() { Score.combo = 9u; Score.bare = 9u; }
        void Again() { if (Score.bare == 9u) { Score = Score {}; Probe.again = Score.combo + Score.bare; } }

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
        void CountSprites(Sprite s) { Probe.sprites++; }
        void CountNotes(Note n) { Probe.notes++; Probe.lanes += n.index; Probe.times += n.time; }
        void CountOthers(in Health h, Frozen, !Note) { Probe.others++; Probe.hurt += h.hp; }

        void Change(Entity e, Note n)
        {
            if (n.index < 10u) cmd.Emit(Hit(e, n.time + 1u)); else cmd.Remove(e, Frozen);
            if (n.index == 0u) { Buff kept = buffOf(3u, 0u); if (n.index > 0u) kept.left = 9u; else kept.left = 1u; cmd.Add(e, Buff(1u, Probe.frozen++ + 20u), buffOf(2u, 30u), kept, Health(1u)); }
        }
        Buff buffOf(uint key, uint left) { Buff b; b.key = key; b.left = left; return b; }
        void Tell(Hit h) { Probe.damage += h.damage; }
        void Buffs(ref Buff b) { Probe.buffs += b.left + b.key; }
        void Parents(Entity e, Note, Frozen) { Probe.children += childCount(e); }
        void Clear(Entity e, Note, Frozen) { cmd.Delete(e); }
        void Gone(Entity e, Note) { Probe.gone++; }
        void Deaths(Deleted d) { Probe.deaths++; }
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
        Assert.That(At(Field.Buffs), Is.EqualTo(57u));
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
        void Say() { Probe.sum = sum("1234"); Probe.one = sum("7"); Probe.same = sum("1234") + sum("7"); Probe.helper = wide(); }
        void See(in Word w) { Probe.made += w.count * 1000u + w.last; }
        """;

    [Test]
    public void AStringIsItsCharacters() => Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("strings.xs", Strings)]), frames: 1),
        Is.EqualTo(new uint[] { 1234, 7, 1241, 0, 300000u + 0x685Cu, 3000u + 'z' }));

    [Test]
    public void SpawnChildAndSetTagRunOnGpu()
    {
        const string src = """
            component Index { uint i; }
            tag On;
            prefab Node { Index; }
            singleton State { uint step; }
            singleton Probe { uint children; uint onCount; uint offCount; }

            Entity makeChild(Entity parent, uint i) { return cmd.SpawnChild(parent, Node, Index(i)); }
            void Start() { Build(); }
            void Build()
            {
                Entity root = cmd.Spawn(Node, Index(0u));
                makeChild(root, 1u);
                makeChild(root, 2u);
                cmd.SpawnChild(root, Node, Index(3u));
            }
            void Frame() { Reset(); Toggle(); Count(); Step(); }
            void Reset() { Probe.onCount = 0u; Probe.offCount = 0u; }
            void Toggle(Entity e, in Index idx) { cmd.Set(e, On, State.step == 0u ? (idx.i & 1u) != 0u : idx.i == 0u); }
            void Count(Entity e, in Index idx)
            {
                if (idx.i == 0u) Probe.children = childCount(e);
                if (has<On>(e)) Probe.onCount++; else Probe.offCount++;
            }
            void Step() { State.step++; }
            """;

        FrameProbe.Play(SpineBackend.CompileFrames([("tree_set.xs", src)]), world =>
        {
            Assert.That(world.Run(1)[..3], Is.EqualTo(new uint[] { 3u, 2u, 2u }));
            Assert.That(world.Run(1)[..3], Is.EqualTo(new uint[] { 3u, 1u, 3u }));
        });
    }

    [Test]
    public void EmptyStringAndCharLiteralsRunOnGpu()
    {
        const string src = """
            const uint Ellipsis = '…';
            singleton Probe { uint emptyLen; uint ascii; uint nl; uint wide; uint fromConst; }
            uint len(Characters s) { return s.count; }
            void Frame() { Check(); }
            void Check() { Probe.emptyLen = len(""); Probe.ascii = 'A'; Probe.nl = '\n'; Probe.wide = '…'; Probe.fromConst = Ellipsis; }
            """;

        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("chars.xs", src)]), frames: 1);
        Assert.That(probe[..5], Is.EqualTo(new uint[] { 0u, 65u, 10u, 0x2026u, 0x2026u }));
    }
}
