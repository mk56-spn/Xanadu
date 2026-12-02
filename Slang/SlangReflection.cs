using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Xanadu.Slang;

/// <summary>
/// Reads Slang's JSON reflection output into a <see cref="CompiledShader"/>: samplers, uniform buffers,
/// <see cref="ShaderParam"/>s, structured buffer element strides and <see cref="BufferLayout"/>s.
/// </summary>
internal static class SlangReflection
{
    public static CompiledShader Read(byte[] spirv, JsonElement root, int samplerSpace, int uniformSpace)
    {
        var samplers = new SortedDictionary<int, string>();
        int uniformBuffers = 0;
        var bufferBytes = new Dictionary<string, int>();
        var bufferLayouts = new Dictionary<string, BufferLayout>();
        ShaderParam[] parameters = [];
        int paramsSize = 0;

        foreach (JsonElement parameter in root.GetProperty("parameters").EnumerateArray())
        {
            if (!parameter.TryGetProperty("binding", out JsonElement binding) ||
                !binding.TryGetProperty("index", out JsonElement indexElement))
                continue;

            // Slang leaves the space out when it is 0 (a vertex stage's depth sampler).
            int space = binding.TryGetProperty("space", out JsonElement spaceElement) ? spaceElement.GetInt32() : 0;
            int index = indexElement.GetInt32();
            string name = parameter.GetProperty("name").GetString() ?? "";
            JsonElement type = parameter.GetProperty("type");
            string kind = type.GetProperty("kind").GetString() ?? "";

            if (binding.TryGetProperty("kind", out JsonElement bindingKind) && bindingKind.GetString() == "uniform")
                continue;

            bool buffer = type.TryGetProperty("baseShape", out JsonElement shape) && shape.GetString() == "structuredBuffer";
            if (buffer && type.TryGetProperty("resultType", out JsonElement held) && held.TryGetProperty("sizes", out JsonElement heldSizes))
            {
                string bare = name[(name.LastIndexOfAny([':', '.']) + 1)..];
                int stride = bufferBytes.GetValueOrDefault(bare);
                foreach (JsonElement size in heldSizes.EnumerateArray())
                    stride = Math.Max(stride, size.GetProperty("value").GetInt32());
                bufferBytes[bare] = stride;
                if (BufferLayout.FromReflection(held, stride) is { } layout)
                    bufferLayouts[bare] = layout;
            }
            bool image = type.TryGetProperty("access", out JsonElement access) && access.GetString() == "readWrite"; // a graph's image
            if (space == samplerSpace && kind == "resource" && !buffer && !image && index < StackBuild.NoSampler)
                samplers[index] = name;
            else if (space == uniformSpace && kind == "constantBuffer")
            {
                uniformBuffers = Math.Max(uniformBuffers, index + 1);
                if (index == 1)
                    (parameters, paramsSize) = Fields(type);
            }
        }

        // Global uniforms (a level shader's, bound to buffer 1) are listed one by one.
        List<ShaderParam> globals = [];
        int globalsEnd = 0;
        foreach (JsonElement parameter in root.GetProperty("parameters").EnumerateArray())
        {
            if (parameter.TryGetProperty("binding", out JsonElement binding) &&
                binding.TryGetProperty("kind", out JsonElement bindingKind) && bindingKind.GetString() == "uniform")
            {
                ShaderParam param = Field(parameter);
                globals.Add(param);
                globalsEnd = Math.Max(globalsEnd, param.Offset + param.Size);
            }
        }

        if (globals.Count > 0)
        {
            parameters = [.. parameters, .. globals];
            paramsSize = Math.Max(paramsSize, (globalsEnd + 15) / 16 * 16);
            uniformBuffers = Math.Max(uniformBuffers, 2);
        }

        var names = new string[samplers.Count == 0 ? 0 : samplers.Keys.Max() + 1];
        foreach ((int index, string name) in samplers)
            names[index] = name;

        return new CompiledShader(spirv, names, (uint)uniformBuffers, parameters, paramsSize)
        {
            BufferBytes = bufferBytes,
            BufferLayouts = bufferLayouts,
        };
    }

    private static (ShaderParam[] Params, int Size) Fields(JsonElement constantBuffer)
    {
        var list = new List<ShaderParam>();
        JsonElement element = constantBuffer.GetProperty("elementType");
        int end = 0;
        foreach (JsonElement field in element.GetProperty("fields").EnumerateArray())
        {
            ShaderParam param = Field(field);
            list.Add(param);
            end = Math.Max(end, param.Offset + param.Size);
        }

        return (list.ToArray(), (end + 15) / 16 * 16);
    }

    /// <summary>One value's name, place, size, kind and <c>[Default]</c>: a struct field or a global uniform.</summary>
    private static ShaderParam Field(JsonElement field)
    {
        JsonElement binding = field.GetProperty("binding");
        int offset = binding.GetProperty("offset").GetInt32();
        int size = binding.GetProperty("size").GetInt32();
        JsonElement type = field.GetProperty("type");
        string scalar = type.TryGetProperty("scalarType", out JsonElement s) ? s.GetString() ?? ""
            : type.TryGetProperty("elementType", out JsonElement e) && e.TryGetProperty("scalarType", out JsonElement es) ? es.GetString() ?? ""
            : "";

        Vector4 fallback = default;
        bool fit = false, colour = false;
        string[]? options = null;
        string? asset = null;
        if (field.TryGetProperty("userAttribs", out JsonElement attributes))
            foreach (JsonElement attribute in attributes.EnumerateArray())
            {
                string? attrName = attribute.GetProperty("name").GetString();
                fit |= attrName == "Fit";
                colour |= attrName == "Colour";
                if (attrName == "Options")
                    options = OptionNames(attribute.GetProperty("arguments"));
                if (attrName == "Asset")
                    asset = FirstString(attribute.GetProperty("arguments"));
                if (attrName == "Default")
                {
                    float[] values = [.. attribute.GetProperty("arguments").EnumerateArray()
                        .Select(a => a.ValueKind switch
                        {
                            JsonValueKind.Number => a.GetSingle(),
                            JsonValueKind.True => 1f,
                            _ => 0f,
                        })];
                    fallback = new Vector4(At(values, 0), At(values, 1), At(values, 2), At(values, 3));
                }
            }

        string kind = type.TryGetProperty("kind", out JsonElement k) ? k.GetString() ?? "" : "";
        int rows = kind == "matrix" && type.TryGetProperty("rowCount", out JsonElement r) ? r.GetInt32() : 1;
        int columns = kind switch
        {
            "matrix" when type.TryGetProperty("columnCount", out JsonElement c) => c.GetInt32(),
            "vector" when type.TryGetProperty("elementCount", out JsonElement c) => c.GetInt32(),
            _ => Math.Clamp(size / 4, 1, 4),
        };

        bool isAsset = !string.IsNullOrWhiteSpace(asset);
        return new ShaderParam(field.GetProperty("name").GetString() ?? "", offset, size,
            isAsset || scalar is "int32" or "uint32" or "bool", fallback, scalar == "bool",
            rows, columns, isAsset || scalar == "uint32")
        {
            Fit = fit,
            Options = options,
            Colour = colour && size >= 12 && scalar == "float32",
            Asset = isAsset ? asset : null,
        };
    }

    private static string? FirstString(JsonElement arguments)
    {
        foreach (JsonElement argument in arguments.EnumerateArray())
        {
            string? text = argument.ValueKind == JsonValueKind.String ? argument.GetString()
                : argument.ValueKind == JsonValueKind.Object && argument.TryGetProperty("string", out JsonElement s) ? s.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }
        return null;
    }

    /// <summary>The names an <c>[Options]</c> attribute gives, split by |; null when it gives none.</summary>
    private static string[]? OptionNames(JsonElement arguments)
    {
        foreach (JsonElement argument in arguments.EnumerateArray())
        {
            string? text = argument.ValueKind == JsonValueKind.String ? argument.GetString()
                : argument.ValueKind == JsonValueKind.Object && argument.TryGetProperty("string", out JsonElement s) ? s.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(text))
                return text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }
        return null;
    }

    private static float At(float[] values, int index) => index < values.Length ? values[index] : 0f;
}
