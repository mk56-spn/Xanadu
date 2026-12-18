using System.Collections.Generic;
using System.Globalization;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Keeps the IDE's dock between runs (<c>Assets/Shaders/Spine/ide/layout.xs</c>): the world reports its dock each frame
/// as rows in <c>ideDock</c>, written to the player's folder (<see cref="IShaderStackStore.KeepDock"/>) when they change
/// and the world isn't in the middle of a drag; at start the kept rows go back in <c>ideDockWas</c>, which the world
/// builds its dock from, or the first layout when they don't make a whole dock. A row is four numbers on a line.
/// </summary>
internal sealed class IdeDockKeep
{
    /// <summary>The most rows a dock has: as many as <c>IdeDockRows</c>.</summary>
    public const int MostRows = 32;

    private readonly uint[] _was;
    private uint[] _kept;

    public IdeDockKeep()
    {
        _was = Read();
        _kept = _was;
    }

    /// <summary>What goes in <c>ideDockWas</c>: (1, rows following, 0, 0), then the rows kept.</summary>
    public void Was(Span<uint> inbox)
    {
        inbox[0] = 1;
        inbox[1] = (uint)(_was.Length / 4);
        _was.AsSpan().CopyTo(inbox[4..]);
    }

    /// <summary>The number of <c>uint4</c> rows <see cref="Was"/> fills.</summary>
    public int WasRows => 1 + _was.Length / 4;

    /// <summary>Takes the world's <c>ideDock</c> outbox: keeps it when it changed, unless <paramref name="holds"/> (a drag under way).</summary>
    public void Now(ReadOnlySpan<uint> outbox, bool holds)
    {
        if (holds || outbox.Length < 4)
            return;
        int rows = (int)Math.Min(outbox[0], MostRows);
        if (rows == 0 || outbox.Length < 4 + rows * 4)
            return;
        ReadOnlySpan<uint> now = outbox.Slice(4, rows * 4);
        if (now.SequenceEqual(_kept))
            return;
        _kept = now.ToArray();
        var text = new System.Text.StringBuilder();
        for (int at = 0; at < _kept.Length; at += 4)
            text.Append(CultureInfo.InvariantCulture, $"{_kept[at]} {_kept[at + 1]} {_kept[at + 2]} {_kept[at + 3]}\n");
        if (ShaderStacks.Store.KeepDock(text.ToString()) is { } problem)
            Console.Error.WriteLine($"the IDE's dock wasn't kept: {problem}");
    }

    private static uint[] Read()
    {
        string? text;
        try
        {
            text = ShaderStacks.Store.Dock();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            return [];
        }
        if (text is null)
            return [];
        var words = new List<uint>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4 || words.Count >= MostRows * 4)
                return [];
            foreach (string part in parts)
            {
                if (!uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out uint word))
                    return [];
                words.Add(word);
            }
        }
        return [.. words];
    }
}
