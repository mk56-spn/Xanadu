using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xanadu.Graph;

/// <summary>What a chart is: the JSON an agent writes (format in <c>Tools/Graph/README.md</c>).</summary>
internal sealed record GraphSpec
{
    public string Title { get; init; } = "";
    public string? Subtitle { get; init; }
    public string? Note { get; init; }
    public GraphKind Kind { get; init; } = GraphKind.Bar;

    /// <summary>The category names along the x axis (bars and lines); a line or scatter with points leaves it out.</summary>
    public string[]? X { get; init; }

    public string? XLabel { get; init; }
    public string? YLabel { get; init; }
    public double? YMin { get; init; }
    public double? YMax { get; init; }

    /// <summary>Print each bar's value at its end. On by default up to <see cref="LabelledBars"/> bars.</summary>
    public bool? Values { get; init; }

    public GraphSeries[] Series { get; init; } = [];

    private const int LabelledBars = 24;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Reads and checks a spec, throwing <see cref="GraphSpecException"/> with what is wrong.</summary>
    public static GraphSpec Load(string json)
    {
        GraphSpec spec = JsonSerializer.Deserialize<GraphSpec>(json, Options) ?? throw new GraphSpecException("empty spec");
        spec.Check();
        return spec;
    }

    public bool ShowValues => Values ?? Series.Length * (X?.Length ?? 0) <= LabelledBars;

    /// <summary>Whether the x axis is numbers (points) rather than named categories.</summary>
    public bool NumericX => Kind == GraphKind.Scatter || (Kind == GraphKind.Line && Series.All(s => s.Points is not null));

    private void Check()
    {
        if (Series.Length == 0)
            throw new GraphSpecException("no series");
        if (NumericX)
        {
            foreach (GraphSeries series in Series)
                if (series.Points is not { Length: > 0 } points || points.Any(p => p.Length != 2))
                    throw new GraphSpecException($"series '{series.Name}' needs points as [[x, y], …]");
            return;
        }

        if (X is not { Length: > 0 } x)
            throw new GraphSpecException($"a {Kind.ToString().ToLowerInvariant()} chart needs \"x\": the category names");
        foreach (GraphSeries series in Series)
            if (series.Values is not { } values || values.Length != x.Length)
                throw new GraphSpecException($"series '{series.Name}' needs {x.Length} values, one per x category");
    }
}

internal sealed record GraphSeries
{
    public string Name { get; init; } = "";

    /// <summary>One value per x category.</summary>
    public double[]? Values { get; init; }

    /// <summary>Points as [x, y] pairs, for a numeric x axis.</summary>
    public double[][]? Points { get; init; }
}

internal enum GraphKind
{
    /// <summary>Vertical bars, grouped by category when there are several series.</summary>
    Bar,

    /// <summary>Horizontal bars: long category names, rankings.</summary>
    HBar,

    /// <summary>One line per series, over categories or numeric points.</summary>
    Line,

    /// <summary>Markers only, numeric x and y.</summary>
    Scatter,
}

internal sealed class GraphSpecException(string message) : Exception(message);
