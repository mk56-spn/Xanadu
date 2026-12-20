module ide.code_text;

// Reads text sent by the host (ide.code_tabs, ide.code_status): four characters per uint, low byte first, sixteen per uint4
// row.

/// Character `k` of a row. `k` can be the index in the whole text; only k % 16 is used.
public uint charAt(uint4 row, uint k)
{
    return (row[(k >> 2) & 3] >> ((k & 3) * 8)) & 0xFF;
}
