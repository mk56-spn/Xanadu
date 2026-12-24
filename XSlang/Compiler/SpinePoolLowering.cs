using System.Globalization;

namespace XSlang.Compiler;

/// <summary>
/// Lowers <c>pool Surface</c> and <c>pool Buffer</c> declarations, checking every option: a typo or a value of the wrong
/// shape is a compile error at the pool's line, never silently a default.
/// </summary>
internal static class SpinePoolLowering
{
    internal static readonly string[] SurfaceKeys = ["format", "size", "mips", "depthStencil", "life", "history", "cached", "after"];
    internal static readonly string[] BufferKeys = ["type", "rows", "file", "bytes"];
    internal static readonly string[] Formats = ["rgba16f", "rgba32f", "rgba8", "rgba8unorm", "rg16f", "r32f"];

    public static void Add(PoolItem pool, List<SpineSurfacePool> surfaces, List<SpineBufferPool> buffers, string label)
    {
        (int count, string? countExpr) = Count(pool, label);
        if (pool.Kind == PoolKind.Surface)
        {
            foreach (string key in pool.Options.Keys)
                if (Array.IndexOf(SurfaceKeys, key) < 0)
                    throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: '{key}' isn't a surface pool's; it takes {string.Join(", ", SurfaceKeys)}");
            string format = pool.Options.TryGetValue("format", out string? fmt) ? fmt.Trim() : "rgba16f";
            if (Array.IndexOf(Formats, format) < 0)
                throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: format '{format}' isn't one of {string.Join(", ", Formats)}");
            PoolLife life = pool.Options.TryGetValue("life", out string? lifeStr) ? lifeStr.Trim() switch
            {
                "one_frame" => PoolLife.OneFrame,
                "multi_frame" => PoolLife.MultiFrame,
                var other => throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: life is one_frame or multi_frame, not '{other}'"),
            } : PoolLife.OneFrame;
            bool history = Bool(pool, "history", label, false);
            bool cached = Bool(pool, "cached", label, false);
            bool depthStencil = Bool(pool, "depthStencil", label, false);
            (int mips, string? mipsExpr) = WholeOrExpr(pool, "mips", label, 1, 1);
            (int width, int height, bool screenSized, string? widthExpr, string? heightExpr) = Size(pool, label);
            string[] after = pool.Options.TryGetValue("after", out string? a) ? a.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
            surfaces.Add(new SpineSurfacePool(pool.Name, count, format, width, height, screenSized, mips, depthStencil, life, history, cached, after)
            {
                SourceLabel = label,
                Line = pool.Line,
                WidthExpr = widthExpr,
                HeightExpr = heightExpr,
                CountExpr = countExpr,
                MipsExpr = mipsExpr,
            });
        }
        else
        {
            string kindName = pool.Kind == PoolKind.List ? "List" : "Buffer";
            foreach (string key in pool.Options.Keys)
                if (Array.IndexOf(BufferKeys, key) < 0)
                    throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name}: '{key}' isn't a {kindName.ToLowerInvariant()}'s; it takes {string.Join(", ", BufferKeys)}");
            string elemType = pool.Options.TryGetValue("type", out string? t) ? t.Trim()
                : throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name} needs a row type (type: T)");
            string rows = pool.Options.TryGetValue("rows", out string? r) ? r.Trim()
                : throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name} needs how many rows a slot holds (rows: n)");
            string? file = pool.Options.TryGetValue("file", out string? f) ? f.Trim().Trim('"') : null;
            if (file is { Length: 0 })
                throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name}: file names no file");
            string? asset = pool.Options.TryGetValue("bytes", out string? b) ? b.Trim().Trim('"') : null;
            if (asset is { Length: 0 })
                throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name}: bytes names no file");
            if (asset is not null && file is not null)
                throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name}: file and bytes both fill it; it takes one");
            if (asset is not null && elemType != "uint")
                throw new XsError(label, pool.Line, $"pool {kindName} {pool.Name}: bytes fills a buffer of uint rows (type: uint), not {elemType}");
            string? countBuffer = null;
            if (pool.Kind == PoolKind.List)
            {
                countBuffer = $"_spineListLen_{pool.Name}";
                buffers.Add(new SpineBufferPool(countBuffer, 1, "uint", countExpr ?? count.ToString(CultureInfo.InvariantCulture), null, null, pool.Line, label));
            }
            buffers.Add(new SpineBufferPool(pool.Name, count, elemType, rows, file, asset, pool.Line, label) { CountBuffer = countBuffer, CountExpr = countExpr, Uncompared = pool.AttributeList.Any(a => a.Name == "Uncompared") });
        }
    }

    private static (int Value, string? Expr) Count(PoolItem pool, string label)
    {
        string raw = pool.Count.Trim();
        if (int.TryParse(raw.TrimEnd('u', 'U'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
        {
            if (count < 1)
                throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: count must be at least 1, not {count}");
            return (count, null);
        }
        if (raw.Length == 0)
            throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: count '{raw}' isn't a whole number");
        return (1, raw);
    }

    private static bool Bool(PoolItem pool, string key, string label, bool fallback)
    {
        if (!pool.Options.TryGetValue(key, out string? raw))
            return fallback;
        return raw.Trim().ToLowerInvariant() switch
        {
            "true" => true,
            "false" => false,
            var other => throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: {key} is true or false, not '{other}'"),
        };
    }

    private static (int Value, string? Expr) WholeOrExpr(PoolItem pool, string key, string label, int fallback, int least)
    {
        if (!pool.Options.TryGetValue(key, out string? raw))
            return (fallback, null);
        string s = raw.Trim();
        if (int.TryParse(s.TrimEnd('u', 'U'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            if (value < least)
                throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: {key} '{s}' is a whole number, at least {least}");
            return (value, null);
        }
        if (s.Length == 0)
            throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: {key} '{s}' is a whole number, at least {least}");
        return (fallback, s);
    }

    private static (int Width, int Height, bool ScreenSized, string? WidthExpr, string? HeightExpr) Size(PoolItem pool, string label)
    {
        if (!pool.Options.TryGetValue("size", out string? raw))
            return (0, 0, true, null, null);
        string s = raw.Trim();
        if (s == "screen")
            return (0, 0, true, null, null);
        if (!s.StartsWith('(') || !s.EndsWith(')'))
            throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: size is screen or (width, height), not '{s}'");
        string inner = s[1..^1];
        int comma = TopLevelComma(inner);
        if (comma < 0)
            throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: size is screen or (width, height), not '{s}'");
        string left = inner[..comma].Trim(), right = inner[(comma + 1)..].Trim();
        if (left.Length == 0 || right.Length == 0)
            throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: size is screen or (width, height), not '{s}'");
        if (Whole(left, out int w) && Whole(right, out int h))
            return (w, h, false, null, null);
        return (0, 0, false, left, right);

        static bool Whole(string text, out int value) =>
            int.TryParse(text.TrimEnd('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 1;
    }

    private static int TopLevelComma(string text)
    {
        int depth = 0, found = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0)
            {
                if (found >= 0) return -1;
                found = i;
            }
        }
        return found;
    }
}
