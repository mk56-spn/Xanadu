using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>The commands a system gives and the prefabs it spawns and runs over (Docs/xslang/frame-lists.md §5.1, §5.5).</summary>
public sealed class FrameCommandTests
{
    private const string World = """
        component Health { int hp; }
        component Lane { uint index; }
        component Hold { float time, end; }
        component NoteTime { float time; }
        tag Frozen;
        relation Buff by key { uint key; float left; }
        event Hit { Entity target; int damage; }
        singleton Game { uint n; }
        prefab Sprite { Lane(1); }
        prefab Note : Sprite { NoteTime; Lane(0); Frozen; }
        """;

    private static string[] Problems(string source) => [.. FrameProgramTests.Read(World + "\n" + source).Problems.Select(p => p.Problem)];

    private static string Body(string body) => $"void Frame() {{ A(); }} void A(Entity e, in Health h) {{ {body} }}";

    private static void Refuses(string source, string words) =>
        Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    private static void Takes(string source) => Assert.That(Problems(source), Is.Empty);

    [Test]
    public void EachVerbTakesWhatItsFormSays()
    {
        Takes(Body("""
            Entity a = cmd.Spawn(); Entity b = cmd.Spawn(Note); cmd.Spawn(Note, Lane(2u), Buff(1u, 2.0)); cmd.Spawn(Health(3), Frozen);
            b = cmd.Spawn(Note);
            if (h.hp < 0) cmd.Delete(e); else cmd.Add(e, Frozen);
            cmd.Add(e, Health(h.hp + 1), Frozen); cmd.Remove(e, Health, Frozen, Buff(3u)); cmd.Emit(Hit(e, 1));
            cmd.AddChild(e, a); cmd.AddChild(e, b, 0); cmd.RemoveChild(e, a);
            Health full = Health(9); cmd.Spawn(Note, full); cmd.Add(a, h);
            """));
        Refuses(Body("Health full; cmd.Remove(e, full);"), "takes a component by its name: Health");
        Refuses(Body("uint full = 1u; cmd.Add(e, full);"), "full is not one");
        Refuses(Body("cmd.Kill(e);"), "there is no cmd.Kill: the commands are Emit, EmitAfter, Spawn");
        Refuses(Body("cmd.Add(e);"), "write 'cmd.Add(e, Component(…), Tag, …)'");
        Refuses(Body("cmd.Add(e, Frozen());"), "tag Frozen holds nothing");
        Refuses(Body("cmd.Add(e, Note);"), "an entity is made from prefab Note when it spawns");
        Refuses(Body("cmd.Add(e, h.hp);"), "cmd.Add takes components, tags and relations");
        Refuses(Body("cmd.Remove(e, Buff);"), "a relation is removed by its key: Buff(key)");
        Refuses(Body("cmd.Remove(e, Health(1));"), "takes a component by its name: Health");
        Refuses(Body("cmd.Spawn(Note(1));"), "give the components that differ after it");
        Refuses(Body("cmd.Spawn(Note, Sprite);"), "an entity is made from one prefab, written first");
    }

    [Test]
    public void EmitAfterTakesSecondsAndAnEvent()
    {
        Takes(Body("cmd.EmitAfter(2, Hit(e, 1)); cmd.EmitAfter(h.hp * 0.5, Hit(e, 2));"));
        Refuses(Body("cmd.EmitAfter(Hit(e, 1));"), "write 'cmd.EmitAfter(seconds, Hit(…))'");
        Refuses(Body("cmd.EmitAfter(2, Health(1));"), "write 'cmd.EmitAfter(seconds, Hit(…))'");
    }

    [Test]
    public void AFunctionsValueIsAPart()
    {
        const string full = " Health full(int hp) { Health h; h.hp = hp; return h; } uint most() { return 3; } ";
        Takes(Body("cmd.Spawn(Note, full(3)); cmd.Add(e, full(h.hp));") + full);
        Takes("prefab Big : Note { full(9); } singleton Boss : Big { full(99); } void Frame() { }" + full);
        Refuses(Body("cmd.Spawn(most());") + full, "most is not one");
        Refuses("prefab Big : Note { most(); } void Frame() { }" + full, "most is neither");
        Refuses("prefab Big : Note { Health(1); full(9); } void Frame() { }" + full, "lists Health twice");
    }

    [Test]
    public void ACommandStandsAlone()
    {
        Refuses(Body("uint n = cmd.Delete(e);"), "cmd.Delete is a statement of its own");
        Refuses(Body("cmd.AddChild(e, cmd.Spawn(Note));"), "keep a new entity in a variable");
        Refuses("void Frame() { A(); } void A() { cmd.Emit(Health(1)); } float4 L(Note n, Pixel px) { cmd.Spawn(); return float4(0, 0, 0, 0); }", "a look only draws");
    }

    [Test]
    public void APrefabsFieldsAreReadThroughItsName()
    {
        string Over(string body, string extra = "") => $"void Frame() {{ A(); }} void A(Note n{extra}) {{ {body} }}";
        Takes(Over("if (n.time > 1.0 && n.index == 2u) Game.n++;"));
        Takes(Over("t.time = n.time + 1.0;", ", ref NoteTime t"));
        Refuses(Over("if (n.hp > 1) Game.n++;"), "no component of Note has a field hp");
        Refuses(Over("n.time = 1.0;"), "n.time is read through Note: to write it, take 'ref NoteTime'");
        Refuses(Over("cmd.Delete(n);"), "n names the fields of what Note makes, not the entity");
        Refuses("prefab Both : Note { Hold; } void Frame() { A(); } void A(Both b) { if (b.time > 1.0) Game.n++; }", "NoteTime and Hold both have a field time");
    }

    [Test]
    public void APrefabHoldsItsBasesPartsWithItsOwnInTheirPlace()
    {
        FrameProgram program = FrameProgramTests.Read(World + "\nvoid Frame() { }");
        FrameType note = program.Type(program.Modules[0], "Note")!;
        Assert.That(FramePrefabs.Chain(program, note).Select(p => p.Name), Is.EqualTo(new[] { "Note", "Sprite" }));
        Assert.That(FramePrefabs.Parts(program, note).Select(p => (p.Type.Name, p.Member.Arguments?.Single())),
            Is.EqualTo(new[] { ("Lane", "0"), ("NoteTime", null), ("Frozen", null) }));
        Refuses("prefab A : B { } prefab B : A { } void Frame() { }", "prefab A is built on itself: A : B : A");
        Refuses("prefab A : Health { } void Frame() { }", "built on Health, which is not a prefab");
        Refuses("prefab A { Game; } void Frame() { }", "Game is neither");
        Refuses("prefab A { Frozen; Frozen; } void Frame() { }", "lists Frozen twice");
    }

    [Test]
    public void ASpawnRaisesOnlyWhatItMakes()
    {
        const string make = "void Make() { cmd.Spawn(Note); } void Tell(Added<Health> a) { Game.n++; } void Seen(Added<Lane> a) { Game.n++; }";
        Takes($"void Frame() {{ Tell(); Make(); Seen(); }} {make}");
        Refuses($"void Frame() {{ Seen(); Make(); Tell(); }} {make}", "Added<Lane>: Frame/Seen reads it before Frame/Make sends it");
    }

    [Test]
    public void ManyThreadsDontWriteASingletonWhole() =>
        Refuses("void Frame() { A(); } void A(in Health h) { Game = Game {}; }", "it can't write Game whole");

    [Test]
    public void AHelpersCommandsAreItsCallers()
    {
        const string helpers = "void Hurt(Entity e) { cmd.Emit(Hit(e, 1)); } void Deep(Entity e) { Hurt(e); cmd.Add(e, Frozen); }";
        Takes($"void Frame() {{ A(); B(); }} {helpers} void A(Entity e, in Health h) {{ Deep(e); }} void B(Hit h) {{ Game.n++; }}");
        Refuses($"void Frame() {{ B(); A(); }} {helpers} void A(Entity e, in Health h) {{ Deep(e); }} void B(Hit h) {{ Game.n++; }}", "Hit: Frame/B reads it before Frame/A sends it");
        Refuses("void Frame() { } void Hurt(Entity e) { cmd.Emit(Health(1)); }", "cmd.Emit takes an event");
        Refuses($"void Frame() {{ }} {helpers} float4 L(Entity e, Note n, Pixel px) {{ Deep(e); return float4(0, 0, 0, 0); }}", "L: a look only draws, but Deep gives cmd.Add");
    }

    [Test]
    public void SpawnChildSetAndReturnSpawn()
    {
        Takes(Body("Entity c = cmd.SpawnChild(e, Note, Lane(2u)); cmd.SpawnChild(e, Frozen); cmd.Set(e, Frozen, h.hp > 0);"));
        Takes("void Frame() { A(); } Entity make(Entity p) { return cmd.SpawnChild(p, Note); } Entity bare() { return cmd.Spawn(Note); } void A(Entity e, in Health h) { Entity a = make(e); Entity b = bare(); }");
        Refuses(Body("cmd.Set(e, Health, h.hp > 0);"), "cmd.Set turns a tag on or off");
        Refuses(Body("cmd.Set(e, Frozen(), h.hp > 0);"), "cmd.Set turns a tag on or off");
        Refuses(Body("return cmd.Spawn(Note);"), "only a helper returns a new entity");
        Refuses("void Frame() { Read(); Make(); } void Read(TagRemoved<Frozen> r) { Game.n++; } void Make(Entity e, in Health h) { cmd.Set(e, Frozen, h.hp > 0); }", "TagRemoved<Frozen>: Frame/Read reads it before Frame/Make sends it");
    }
}
