module ide.code_words;

// Words the host sends the code's chrome (ide.code_tabs, ide.code_status): characters four a uint, low byte first, sixteen
// to a uint4 row.

/// Character <k> of a row of packed words.
public uint charAt(uint4 row, uint k)
{
    return (row[(k >> 2) & 3u] >> ((k & 3u) * 8u)) & 0xFFu;
}
