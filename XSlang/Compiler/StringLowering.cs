namespace XSlang.Compiler;

/// <summary>
/// A <c>string</c> declaration as Slang: its bytes packed four to a <c>uint</c>, low byte first (byte <c>i</c> is
/// <c>(Name[i &gt;&gt; 2] &gt;&gt; ((i &amp; 3) * 8)) &amp; 0xFF</c>), padded with zeros, and its byte count as <c>NameLength</c>.
/// </summary>
internal static class StringLowering
{
    public static string Helper(string name, byte[] bytes)
    {
        int words = Math.Max(1, (bytes.Length + 3) / 4);
        var packed = new string[words];
        for (int w = 0; w < words; w++)
        {
            uint word = 0;
            for (int b = 0; b < 4 && w * 4 + b < bytes.Length; b++)
                word |= (uint)bytes[w * 4 + b] << (b * 8);
            packed[w] = $"0x{word:X8}u";
        }

        return $"static const uint {name}[{words}] = {{ {string.Join(", ", packed)} }}; static const uint {name}Length = {bytes.Length}u;";
    }
}
