using System.Collections.Generic;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>
/// What a scene file holds that the plan doesn't know: unknown components, tags, relations and fields (or fields of
/// another type) are skipped by the GPU loader, and reported here once each by name so the author sees them.
/// </summary>
internal static class SceneWarnings
{
    public static List<string> Of(SceneDocument document, SpineSavedLayout saved)
    {
        var components = Fields(saved.Components);
        var relations = Fields(saved.Relations);
        var tags = new HashSet<string>(System.Linq.Enumerable.Select(saved.Tags, t => t.Name), System.StringComparer.Ordinal);
        var reported = new HashSet<string>(System.StringComparer.Ordinal);
        List<string> warnings = [];
        void Warn(string message)
        {
            if (reported.Add(message) && warnings.Count < 32)
                warnings.Add(message);
        }
        foreach (SceneEntity entity in document.Entities)
        {
            foreach (SceneComponentData component in entity.Components)
            {
                if (!components.TryGetValue(component.Name, out Dictionary<string, string>? fields))
                    Warn($"unknown component {component.Name} skipped");
                else
                    CheckFields("component", component.Name, component.Fields, fields, Warn);
            }
            foreach (string tag in entity.Tags)
                if (!tags.Contains(tag))
                    Warn($"unknown tag {tag} skipped");
            foreach (SceneRelationData relation in entity.Relations)
            {
                if (!relations.TryGetValue(relation.Name, out Dictionary<string, string>? fields))
                    Warn($"unknown relation {relation.Name} skipped");
                else
                    CheckFields("relation", relation.Name, relation.Fields, fields, Warn);
            }
        }
        return warnings;
    }

    private static void CheckFields(string kind, string name, IReadOnlyList<SceneFieldData> fields, Dictionary<string, string> known,
        System.Action<string> warn)
    {
        foreach (SceneFieldData field in fields)
        {
            if (!known.TryGetValue(field.Name, out string? type))
                warn($"{kind} {name}: unknown field {field.Name} skipped");
            else if (type != field.Type)
                warn($"{kind} {name}: field {field.Name} is stored as {field.Type}, the plan's is {type}; skipped");
        }
    }

    private static Dictionary<string, Dictionary<string, string>> Fields(IReadOnlyList<SpineSavedKind> kinds)
    {
        var map = new Dictionary<string, Dictionary<string, string>>(System.StringComparer.Ordinal);
        foreach (SpineSavedKind kind in kinds)
        {
            var fields = new Dictionary<string, string>(System.StringComparer.Ordinal);
            foreach (SpineSavedField field in kind.Fields)
                fields[field.Name] = field.Type;
            map[kind.Name] = fields;
        }
        return map;
    }
}
