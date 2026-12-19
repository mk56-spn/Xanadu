using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Singletons built as a prefab, and an entity's events (Docs/xslang/frame-lists.md §5.1, §5.4).</summary>
public sealed class FrameSingletonTests
{
    private const string World = """
        component Health { int hp; }
        component Place { float2 at, size; uint order = 3u; uint seen[4]; float area() { return size.x * size.y; } uint last; }
        component Other { uint order; }
        tag Shown;
        event Press { Entity lane; float time; }
        singleton Game { uint n; }
        prefab Sprite { Place; }
        singleton Field : Sprite { Shown; }
        """;

    private static string[] Problems(string source) => [.. FrameProgramTests.Read(World + "\n" + source).Problems.Select(p => p.Problem)];

    private static void Refuses(string source, string words) =>
        Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    private static void Takes(string source) => Assert.That(Problems(source), Is.Empty);

    private static string Once(string body) => $"void Frame() {{ A(); }} void A(Field f, Game g) {{ {body} }}";

    private static string Many(string body) => $"void Frame() {{ A(); }} void A(Entity e, in Health h, Field f, Game g) {{ {body} }}";

    [Test]
    public void ASingletonBuiltAsAPrefabIsItsEntity()
    {
        Takes(Once("f.order = 4u; f.at = float2(1.0, 2.0); f.last = f.seen[2]; cmd.Add(f, Health(1)); Entity e = f;"));
        Takes("void Frame() { A(); } void A(Entity e, Field, Game g) { g.n++; }");
        Takes("void Frame(Field f) { if (f.order > 2u) A(); } void A(in Health h, !Field, Game g) { g.n++; }");
        Refuses(Once("f.time = 1.0;"), "no component of singleton Field has a field time");
        Refuses(Once("f.area = 1.0;"), "no component of singleton Field has a field area");
        Refuses(Once("cmd.Delete(f);"), "singleton Field is never deleted");
        Refuses(Once("f = cmd.Spawn();"), "f is singleton Field's entity, made once");
        Refuses("singleton Both : Sprite { Other; } void Frame() { A(); } void A(Both b) { b.order = 1u; }", "Place and Other of singleton Both both have a field order");
    }

    [Test]
    public void ManyThreadsWriteItsFieldsOnlyByAtomics()
    {
        Takes(Many("f.order++; f.seen[1] += 2u; f.last = max(f.last, 3u);"));
        Refuses(Many("f.order = 1u;"), "writes f.order only by");
        Refuses(Many("f.at += float2(1.0, 1.0);"), "f.at is a float2: only whole-number fields");
    }

    [Test]
    public void AnEntitysEventsAreCountedAndIndexed()
    {
        static string Over(string body) => $"void Frame() {{ Tap(); A(); }} void Tap(Entity e, in Health h) {{ cmd.Emit(Press(e, 1.0)); }} void A(Entity e, Health h, Press[] presses, Game g) {{ {body} }}";
        Takes(Over("for (uint i = 0u; i < presses.count; i++) if (presses[i].time > 0.5) g.n++;"));
        Refuses(Over("if (presses.length > 1u) g.n++;"), "presses is read as 'presses[i]' and 'presses.count'");
        Refuses("void Frame() { A(); Tap(); } void Tap(Entity e, in Health h) { cmd.Emit(Press(e, 1.0)); } void A(Entity e, Health h, Press[] presses, Game g) { g.n++; }",
            "Press: Frame/A reads it before Frame/Tap sends it");
    }
}
