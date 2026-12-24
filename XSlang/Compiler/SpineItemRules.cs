using System.Globalization;

namespace XSlang.Compiler;

/// <summary>
/// What a Spine program's items may say. A stack-language construct is refused with its file and
/// line instead of being silently ignored, and a uniform's attributes are checked before the plan reads them.
/// </summary>
internal static class SpineItemRules
{
    public static void Reject(Item item, string label)
    {
        string? what = item switch
        {
            ListItem => "list is a stack's: a Spine system declares its own lists inside its body, and a kept buffer is `pool Buffer`",
            ImageItem => "image is a stack's: the Spine draws into a `pool Surface`",
            ResourceItem => "resource isn't part of the Spine: use a component, uniform, inbox or outbox",
            QueryItem => "query is a stack's: the Spine lists entities with each entity e ...",
            BlockItem => "block is a stack's and isn't part of the Spine",
            TextureItem => "texture isn't part of the Spine: sample a bindless texture by index with sampleTexture(...)",
            UseItem use => $"the library call {use.Name}(...) is a stack's and isn't part of the Spine",
            _ => null,
        };
        if (what is not null)
            throw new XsError(label, item.Line, what);
    }

    public static void CheckUniform(UniformItem uniform, string label)
    {
        foreach (XsAttribute attr in uniform.AttributeList)
        {
            if (attr.Name == "Default")
            {
                if (attr.Value is null)
                    throw new XsError(label, attr.Line, $"[Default(...)] uniform {uniform.Name} takes a value");
                string[] parts = attr.Value.Split(',');
                if (parts.Length > 4)
                    throw new XsError(label, attr.Line, $"[Default(...)] uniform {uniform.Name} takes at most four numbers");
                foreach (string part in parts)
                    if (!float.TryParse(part.Trim().TrimEnd('u', 'U', 'f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                        throw new XsError(label, attr.Line, $"[Default({attr.Value})] uniform {uniform.Name}: '{part.Trim()}' isn't a number");
            }
            else if (attr.Name == "Options")
            {
                if (attr.Value is null || attr.Value.Trim().Trim('"').Length == 0)
                    throw new XsError(label, attr.Line, $"[Options(...)] uniform {uniform.Name} takes a quoted list of choices: [Options(\"a|b\")]");
            }
            else
                throw new XsError(label, attr.Line, $"uniform {uniform.Name} takes [Default(...)] or [Options(\"a|b\")]; not [{attr.Name}]");
        }
    }

    /// <summary>The type of a relation's key: one of its fields, a 32-bit whole number or an <c>Entity</c>.</summary>
    public static string KeyType(RelationItem relation, string body, string label)
    {
        if (RelationKeys.TypeOf(body, relation.Key) is not { } type)
            throw new XsError(label, relation.Line, $"relation {relation.Name} is keyed by {relation.Key}, which isn't one of its fields");
        if (!RelationKeys.Fits(type))
            throw new XsError(label, relation.Line, $"relation {relation.Name}'s key {relation.Key} is a {type}; a key is one 32-bit whole number (uint, int, an enum) or an Entity");
        return type;
    }
}
