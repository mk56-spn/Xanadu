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
        int count = Count(pool, label);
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
            int mips = Whole(pool, "mips", label, 1, 1);
            (int width, int height, bool screenSized) = Size(pool, label);
            string[] after = pool.Options.TryGetValue("after", out string? a) ? a.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
            surfaces.Add(new SpineSurfacePool(pool.Name, count, format, width, height, screenSized, mips, depthStencil, life, history, cached, after) { SourceLabel = label });
        }
        else
        {
            foreach (string key in pool.Options.Keys)
                if (Array.IndexOf(BufferKeys, key) < 0)
                    throw new XsError(label, pool.Line, $"pool Buffer {pool.Name}: '{key}' isn't a buffer's; it takes {string.Join(", ", BufferKeys)}");
            string elemType = pool.Options.TryGetValue("type", out string? t) ? t.Trim()
                : throw new XsError(label, pool.Line, $"pool Buffer {pool.Name} needs a row type (type: T)");
            string rows = pool.Options.TryGetValue("rows", out string? r) ? r.Trim()
                : throw new XsError(label, pool.Line, $"pool Buffer {pool.Name} needs how many rows a slot holds (rows: n)");
            string? file = pool.Options.TryGetValue("file", out string? f) ? f.Trim().Trim('"') : null;
            if (file is { Length: 0 })
                throw new XsError(label, pool.Line, $"pool Buffer {pool.Name}: file names no file");
            string? asset = pool.Options.TryGetValue("bytes", out string? b) ? b.Trim().Trim('"') : null;
            if (asset is { Length: 0 })
                throw new XsError(label, pool.Line, $"pool Buffer {pool.Name}: bytes names no file");
            if (asset is not null && file is not null)
                throw new XsError(label, pool.Line, $"pool Buffer {pool.Name}: file and bytes both fill it; it takes one");
            if (asset is not null && elemType != "uint")
                throw new XsError(label, pool.Line, $"pool Buffer {pool.Name}: bytes fills a buffer of uint rows (type: uint), not {elemType}");
            buffers.Add(new SpineBufferPool(pool.Name, count, elemType, rows, file, asset, pool.Line, label));
        }
    }

    private static int Count(PoolItem pool, string label)
    {
        string raw = pool.Count.Trim();
        if (!int.TryParse(raw.TrimEnd('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
            throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: count '{raw}' isn't a whole number");
        if (count < 1)
            throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: count must be at least 1, not {count}");
        return count;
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

    private static int Whole(PoolItem pool, string key, string label, int fallback, int least)
    {
        if (!pool.Options.TryGetValue(key, out string? raw))
            return fallback;
        if (!int.TryParse(raw.Trim().TrimEnd('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < least)
            throw new XsError(label, pool.Line, $"pool {pool.Kind} {pool.Name}: {key} '{raw.Trim()}' is a whole number, at least {least}");
        return value;
    }

    private static (int Width, int Height, bool ScreenSized) Size(PoolItem pool, string label)
    {
        if (!pool.Options.TryGetValue("size", out string? raw))
            return (0, 0, true);
        string s = raw.Trim();
        if (s == "screen")
            return (0, 0, true);
        string inner = s.Trim('(', ')');
        string[] parts = inner.Split(',');
        if (parts.Length == 2 && Whole(parts[0], out int w) && Whole(parts[1], out int h))
            return (w, h, false);
        throw new XsError(label, pool.Line, $"pool Surface {pool.Name}: size is screen or (width, height), not '{s}'");

        static bool Whole(string text, out int value) =>
            int.TryParse(text.Trim().TrimEnd('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 1;
    }
}
