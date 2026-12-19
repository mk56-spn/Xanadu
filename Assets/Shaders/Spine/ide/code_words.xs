module ide.code_words;
use engine.text;

// Words the code's chrome writes (ide.code_tabs, ide.code_status): the host packs characters four a uint, low byte
// first, sixteen to a uint4 row.

/// Character <k> of a row of packed words.
public uint charAt(uint4 row, uint k)
{
    return (row[(k >> 2) & 3u] >> ((k & 3u) * 8u)) & 0xFFu;
}

/// Up to four characters, low byte first, to the first 0.
public void putWord(inout Text t, uint word)
{
    for (uint i = 0u; i < 4u; i++) {
        uint c = (word >> (i * 8u)) & 0xFFu;
        if (c == 0u) return;
        textPut(t, c);
    }
}

/// A whole number's digits.
public void putNumber(inout Text t, uint n)
{
    uint tens = 1u;
    while (tens <= n / 10u) tens *= 10u;
    for (; tens > 0u; tens /= 10u) textPut(t, 0x30u + (n / tens) % 10u);
}

/// Whether two texts say the same, so a text is written only when it changes.
public bool sameText(Text a, Text b)
{
    if (a.count != b.count) return false;
    for (uint k = 0u; k < 32u; k++) if (a.chars[k] != b.chars[k]) return false;
    return true;
}
