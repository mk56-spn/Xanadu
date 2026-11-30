using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangAttributeHoverTests
{
    private SlangCompletions _completions = null!;

    [OneTimeSetUp]
    public void LoadLibrary() =>
        _completions = SlangCompletions.FromSources(ShippedLibrary.Sources, ShaderConstants.FromSources(ShippedLibrary.Sources));

    private Completion? Hover(string line, string word) =>
        _completions.Describe(line, line.IndexOf(word, StringComparison.Ordinal), [line], out _) is [var one, ..] ? one : null;

    [Test]
    public void LibraryAttributesShowTheirFieldsAndDocFromAttributesSlang()
    {
        Completion? def = Hover("[Default(1, 0)] uniform float2 pos;", "Default");
        Assert.That(def, Is.Not.Null);
        Assert.That(def!.Value.Header, Does.StartWith("[Default(float x"));
        Assert.That(def.Value.Doc, Does.Contain("when the material doesn't set one"));

        Completion? global = Hover("[Global] public StructuredBuffer<int> buf;", "Global");
        Assert.That(global, Is.Not.Null);
        Assert.That(global!.Value.Header, Is.EqualTo("[Global]"));
        Assert.That(global.Value.Doc, Does.Contain("read-only global"));

        Completion? grid = Hover("[Grid(64, 36)] ItemVertex deform(ItemVertex v) => v;", "Grid");
        Assert.That(grid, Is.Not.Null);
        Assert.That(grid!.Value.Header, Is.EqualTo("[Grid(int columns, int rows)]"));
        Assert.That(grid.Value.Doc, Does.Contain("columns"));
    }

    [Test]
    public void GraphEcsAndHostAttributesExplainWhatTheyDo()
    {
        Completion? cached = Hover("[Cached] [Size(64)] List<float> items;", "Cached");
        Completion? size = Hover("[Cached] [Size(64)] List<float> items;", "Size");
        Completion? pass = Hover("[Pass(64, over: n)] void step(uint i) {}", "Pass");
        Completion? system = Hover("[System(downwards)] void layout([Parent] Box above, out Box box) {}", "System");
        Completion? parent = Hover("[System(downwards)] void layout([Parent] Box above, out Box box) {}", "Parent");
        Completion? words = Hover("[Words(\"Play\", 24)] List<Glyph> labels;", "Words");

        Assert.That(cached?.Doc, Does.Contain("across frames"));
        Assert.That(size?.Doc, Does.Contain("capacity"));
        Assert.That(pass?.Doc, Does.Contain("compute pass"));
        Assert.That(system?.Doc, Does.Contain("GPU ECS system"));
        Assert.That(parent?.Doc, Does.Contain("parent row"));
        Assert.That(words?.Doc, Does.Contain("literal strings"));
    }

    [Test]
    public void StandardSlangAndScopedVulkanAttributesWork()
    {
        Completion? mutating = Hover("    [mutating] public void move() {}", "mutating");
        Completion? shader = Hover("[shader(\"compute\")] void main() {}", "shader");
        Completion? vkOnPrefix = Hover("[vk::binding(0, 1)] StructuredBuffer<int> a;", "vk");
        Completion? vkOnName = Hover("[vk::binding(0, 1)] StructuredBuffer<int> a;", "binding");

        Assert.That(mutating?.Doc, Does.Contain("modify this"));
        Assert.That(shader?.Doc, Does.Contain("entry point"));
        Assert.That(vkOnPrefix?.Header, Does.StartWith("[vk::binding("));
        Assert.That(vkOnName, Is.EqualTo(vkOnPrefix));
    }

    [Test]
    public void HoveringBracketWorksButSubscriptsAndCommentsDoNot()
    {
        Completion? onBracket = _completions.Describe("[Opaque] [Draw(shade: look)] void f() {}", 0, ["[Opaque] [Draw(shade: look)] void f() {}"], out _)?[0];
        Assert.That(onBracket?.Name, Is.EqualTo("Opaque"));

        Assert.That(Hover("float v = arr[Size];", "Size"), Is.Null);
        Assert.That(Hover("// [Global] comment", "Global"), Is.Null);
    }
}
