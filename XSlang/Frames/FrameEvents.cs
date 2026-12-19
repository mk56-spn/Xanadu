namespace XSlang.Frames;

/// <summary>
/// An entity's events (§5.1): <c>Press[] presses</c> is this frame's <c>Press</c>es whose first field names the entity, in
/// the order they were sent. The event's sort step, which runs once its last sender has, also lists its rows by that
/// entity, in the same dispatch; a system over entities then finds its own by binary search, and stops when it has none.
/// </summary>
internal static class FrameEvents
{
    /// <summary>Threads of the sort step's one workgroup (<c>SpineEvents.SortThreads</c>).</summary>
    private const int SortThreads = 1024;

    /// <summary>The rows of an event by entity: (the entity's id, the event's place in its stream).</summary>
    public static string Buffer(string e) => $"_spineBy_{e}";

    /// <summary>The function the event's sort step ends with.</summary>
    public static string GroupFn(string e) => $"_spineEventsGroup_{e}";

    private static string RangeFn(string e) => $"_spineEventsOf_{e}";

    private static string AtFn(string e) => $"_spineEventsAt_{e}";

    private static string Range(string name) => $"_{name}_range";

    private static IEnumerable<ParamUse> Arrays(FrameFunction system) => system.Shape?.Params.Where(p => p.Role == ParamRole.Events) ?? [];

    public static IReadOnlyList<string> Read(FrameFunction system) => [.. Arrays(system).Select(p => p.Type!.Name).Distinct()];

    /// <summary>Each use of an entity's events is one of them, or how many there are.</summary>
    public static void Check(FrameProgram program, FrameFunction system)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        foreach (ParamUse use in Arrays(system).Where(p => p.Param.Name is not null))
            foreach (int k in system.Uses(use))
                if (!tokens[k + 1].Is("[") && !(tokens[k + 1].Is(".") && tokens[k + 2].Is("count")))
                    program.Problem(system.Module, tokens[k].Line, $"{system.Name}: {use.Param.Name} is read as '{use.Param.Name}[i]' and '{use.Param.Name}.count'");
    }

    /// <summary>What starts the body: the range of each array, and a stop when the entity has none of them.</summary>
    public static string Prefix(FrameFunction system, string entity)
    {
        ParamUse[] arrays = [.. Arrays(system)];
        if (arrays.Length == 0)
            return "";
        string ranges = string.Concat(arrays.Select(a => $" const uint2 {Range(a.Param.Name!)} = {RangeFn(a.Type!.Name)}({entity}.id);"));
        return $"{ranges} if (({string.Join(" | ", arrays.Select(a => $"{Range(a.Param.Name!)}.y"))}) == 0u) return;";
    }

    public static string Count(ParamUse use) => $"{Range(use.Param.Name!)}.y";

    public static string At(ParamUse use, string index) => $"{AtFn(use.Type!.Name)}({Range(use.Param.Name!)}.x + uint({index}))";

    /// <summary>
    /// The functions an event's grouping takes. The sort is bitonic with each step's first pass mirrored, so every
    /// exchange is upwards and rows past the count need no padding. An event for an entity already gone is nobody's.
    /// </summary>
    public static string Functions(FrameProgram program, FrameType e)
    {
        (string n, string by, string field) = (e.Name, $"{Buffer(e.Name)}.slot(0u)", FrameFields.Of(program, e)[0].Name);
        string exchange = $"for (uint i = t; i < n; i += {SortThreads}u) {{{{ uint l = {{0}}; if (l <= i || l >= n) continue; uint2 x = by[i], y = by[l]; if (y.x < x.x || y.x == x.x && y.y < x.y) {{{{ by[i] = y; by[l] = x; }}}} }}}} DeviceMemoryBarrierWithGroupSync();";
        return $$"""
            void {{GroupFn(n)}}(uint t)
            {
                DeviceMemoryBarrierWithGroupSync();
                uint n = _spineEventCount_{{n}}();
                uint2* by = {{by}};
                for (uint i = t; i < n; i += {{SortThreads}}u) { Entity to = _spineEventGet_{{n}}(i).{{field}}; by[i] = uint2(_spineLive(to) ? to.id : 0xFFFFFFFFu, i); }
                DeviceMemoryBarrierWithGroupSync();
                uint size = 1u;
                while (size < n) size <<= 1u;
                for (uint k = 2u; k <= size; k <<= 1u)
                {
                    {{string.Format(exchange, "i ^ (k - 1u)")}}
                    for (uint j = k >> 2u; j > 0u; j >>= 1u) { {{string.Format(exchange, "i ^ j")}} }
                }
            }
            uint _spineEventsFrom_{{n}}(uint id)
            {
                uint lo = 0u, hi = _spineEventCount_{{n}}();
                while (lo < hi) { uint mid = (lo + hi) / 2u; if ({{by}}[mid].x < id) lo = mid + 1u; else hi = mid; }
                return lo;
            }
            uint2 {{RangeFn(n)}}(uint id)
            {
                if (_spineEventCount_{{n}}() == 0u) return uint2(0u, 0u);
                uint from = _spineEventsFrom_{{n}}(id);
                return uint2(from, _spineEventsFrom_{{n}}(id + 1u) - from);
            }
            {{n}} {{AtFn(n)}}(uint at) { return _spineEventGet_{{n}}({{by}}[at].y); }
            """;
    }
}
