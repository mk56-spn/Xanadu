namespace Xanadu.Slang;

/// <summary>
/// One shader data file's rows: the row type they were saved as (the <c>pool Buffer</c>'s <c>type:</c>), the bytes of
/// one row, and every row back to back, laid out as the GPU reads them.
/// </summary>
public sealed record ShaderDataRows(string Type, int Stride, byte[] Bytes)
{
    public int Rows => Stride == 0 ? 0 : Bytes.Length / Stride;
}

/// <summary>
/// The shader data files a <c>pool Buffer … { file: "name" }</c> is filled from and saved to, by name
/// (<c>swarm/points</c>). Storage provides it (<c>GameFiles.Install</c>); nothing else touches those files.
/// </summary>
public interface IShaderDataStore
{
    /// <summary>The rows saved under <paramref name="name"/>; null when there is no such file yet.</summary>
    ShaderDataRows? Read(string name);

    /// <summary>Saves <paramref name="rows"/> under <paramref name="name"/>; null, or why the disk refused.</summary>
    string? Write(string name, ShaderDataRows rows);
}

/// <summary>Where shader data files are read and written: the store installed at start-up, or none.</summary>
public static class ShaderData
{
    public static IShaderDataStore? Store { get; private set; }

    public static void Use(IShaderDataStore? store) => Store = store;
}
