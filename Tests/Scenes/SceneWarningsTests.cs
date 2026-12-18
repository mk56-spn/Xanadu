using System.Linq;
using NUnit.Framework;
using Xanadu.Host;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang.Spine;

namespace Xanadu.Tests.Scenes;

/// <summary>Skipped scene data is reported by name: unknown components, tags, relations and fields (or fields of another type) once each.</summary>
[TestFixture]
public sealed class SceneWarningsTests
{
    private static SpineSavedLayout Layout() => new(
        [new SpineSavedKind("Health", 0, [new SpineSavedField("hp", "int", 0, 4), new SpineSavedField("pos", "float2", 8, 8)])],
        [new SpineSavedKind("Marked", 1, [])],
        [new SpineSavedKind("Aim", 0, [new SpineSavedField("target", "Entity", 0, 4), new SpineSavedField("mark", "uint", 4, 4)], "target", "Entity")],
        new SpineSavedKind("SceneId", 2, []));

    [Test]
    public void UnknownKindsAndFieldsAreReportedOnceEach()
    {
        SceneDocument document = new(1u,
        [
            new SceneEntity(0u, 0u,
            [
                new SceneComponentData("Health", [new SceneFieldData("hp", "int", [1u]), new SceneFieldData("pos", "float2", [2u, 3u])]),
                new SceneComponentData("Ghost", [new SceneFieldData("x", "uint", [4u])]),
            ], ["Marked", "Other"], [new SceneRelationData("Aim", [new SceneFieldData("target", "Entity", [1u]), new SceneFieldData("mark", "uint", [2u])])]),
            new SceneEntity(0u, 0u,
            [
                new SceneComponentData("Health", [new SceneFieldData("hp", "uint", [1u]), new SceneFieldData("speed", "float", [2u])]),
                new SceneComponentData("Ghost", [new SceneFieldData("x", "uint", [4u])]),
            ], ["Other"], [new SceneRelationData("Rival", [])]),
        ]);
        string[] warnings = [.. SceneWarnings.Of(document, Layout())];
        Assert.That(warnings, Is.EqualTo(new[]
        {
            "unknown component Ghost skipped",
            "unknown tag Other skipped",
            "component Health: field hp is stored as uint, the plan's is int; skipped",
            "component Health: unknown field speed skipped",
            "unknown relation Rival skipped",
        }));
    }
}
