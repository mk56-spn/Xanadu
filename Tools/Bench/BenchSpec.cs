using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Xanadu.Bench;

/// <summary>What to measure: one stack, the uniforms to sweep and how long to watch each setting (README.md).</summary>
internal sealed record BenchSpec
{
    /// <summary>The stack, as the shader tool names it (<c>Learn/clouds</c>).</summary>
    public string Shader { get; init; } = "";

    /// <summary>
    /// A Spine plan instead of a stack: the modules it <c>use</c>s (<c>ui.world_view</c>), run as the host's world.
    /// Swept and fixed values are then its scalars.
    /// </summary>
    public string[] Spine { get; init; } = [];

    /// <summary>A whole world instead, run as the game's <c>--stack</c> runs it, songs and sounds too: <c>launcher/launcher</c>, <c>game/gameplay_v6</c>.</summary>
    public string Stack { get; init; } = "";

    /// <summary>Folders searched for the plan's modules before <c>Assets/Shaders/Spine</c> (a probe module in scratch).</summary>
    public string[] Roots { get; init; } = [];

    /// <summary>A scene operation the bench's Spine plan runs once: <c>"save"</c> or <c>"load"</c> (Tools/Bench/Spine/scene_*.json).</summary>
    public string? Scene { get; init; }

    public string? Title { get; init; }

    /// <summary>What is measured, as the results name it.</summary>
    public string Name => Spine.Length > 0 ? "spine: " + string.Join(" + ", Spine) : Stack.Length > 0 ? Stack : Shader;

    /// <summary>The item's size on the 1920x1080 stage.</summary>
    public float[] Size { get; init; } = [960, 540];

    /// <summary>Frames measured for each setting, split over <see cref="Rounds"/>.</summary>
    public int Frames { get; init; } = 240;

    /// <summary>Frames left to settle after each change before measuring.</summary>
    public int Warmup { get; init; } = 30;

    /// <summary>Passes over every setting, so each one's frames are spread over the run.</summary>
    public int Rounds { get; init; } = 3;

    /// <summary>Each uniform and its values: a number, or an array for a vector. Every combination is run.</summary>
    public Dictionary<string, JsonElement> Sweep { get; init; } = [];

    /// <summary>Uniforms held at one value throughout.</summary>
    public Dictionary<string, JsonElement> Fixed { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static BenchSpec Load(string json)
    {
        BenchSpec spec = JsonSerializer.Deserialize<BenchSpec>(json, Options) ?? throw new BenchSpecException("empty spec");
        if (new[] { spec.Shader.Length, spec.Spine.Length, spec.Stack.Length }.Count(length => length > 0) != 1)
            throw new BenchSpecException("one of \"shader\", \"spine\" or \"stack\"");
        // Named as the shader tool shows it (Learn/clouds), or by its whole path.
        if (spec.Shader.Length > 0 && !spec.Shader.StartsWith("Assets/", StringComparison.Ordinal))
            spec = spec with { Shader = "Assets/Shaders/" + spec.Shader.Trim('/') };
        if (spec.Scene is not (null or "save" or "load"))
            throw new BenchSpecException("\"scene\" is \"save\" or \"load\"");
        if (spec.Scene is not null && spec.Spine.Length == 0)
            throw new BenchSpecException("\"scene\" needs \"spine\"");
        if (spec.Size is not [> 0, > 0])
            throw new BenchSpecException("\"size\" is [width, height]");
        if (spec.Frames < 10 || spec.Rounds < 1 || spec.Frames / spec.Rounds < 5)
            throw new BenchSpecException("\"frames\" is at least 10 and at least 5 a round");
        foreach ((string name, JsonElement values) in spec.Sweep)
            if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() == 0)
                throw new BenchSpecException($"sweep \"{name}\" needs an array of values");
        return spec;
    }

    /// <summary>Every combination of the swept values, the first uniform changing slowest.</summary>
    public BenchSetting[] Settings()
    {
        IEnumerable<BenchSetting> all = [new BenchSetting([])];
        foreach ((string name, JsonElement values) in Sweep)
        {
            UniformValue[] each = [.. values.EnumerateArray().Select(value => UniformValue.Of(name, value))];
            all = all.SelectMany(setting => each.Select(value => new BenchSetting([.. setting.Values, value])));
        }

        return [.. all];
    }

    public UniformValue[] Held() => [.. Fixed.Select(pair => UniformValue.Of(pair.Key, pair.Value))];
}

/// <summary>One uniform's value: up to four floats, and how it prints.</summary>
internal readonly record struct UniformValue(string Name, Vector4 Value, int Width)
{
    public static UniformValue Of(string name, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return new UniformValue(name, new Vector4(value.GetSingle(), 0, 0, 0), 1);
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() is >= 1 and <= 4 &&
            value.EnumerateArray().All(part => part.ValueKind == JsonValueKind.Number))
        {
            float[] parts = [.. value.EnumerateArray().Select(part => part.GetSingle())];
            return new UniformValue(name, new Vector4(At(parts, 0), At(parts, 1), At(parts, 2), At(parts, 3)), parts.Length);
        }

        throw new BenchSpecException($"\"{name}\": {value} is not a number or an array of up to four");
    }

    private static float At(float[] parts, int k) => k < parts.Length ? parts[k] : 0;

    public string Shown => Width == 1 ? Format(Value.X)
        : string.Join(", ", new[] { Value.X, Value.Y, Value.Z, Value.W }.Take(Width).Select(Format));

    private static string Format(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>One combination of the swept values.</summary>
internal sealed record BenchSetting(UniformValue[] Values)
{
    public string Label => Values.Length == 0 ? "as set" : string.Join("  ", Values.Select(v => $"{v.Name} {v.Shown}"));
}

internal sealed class BenchSpecException(string message) : Exception(message);
