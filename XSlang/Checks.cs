namespace XSlang;

/// <summary>
/// The compiler's own names: what its tools add to a stack (the IDE's prints, checks and maps) start with
/// <see cref="Reserved"/>. A body may use a reserved declaration without naming it, and reserved systems run first in
/// the frame. The checks themselves are the analysis's Lint layer (<see cref="Analysis"/>).
/// </summary>
public static class Checks
{
    public const string Reserved = "xanadu";

    public static bool IsReserved(string name) => name.StartsWith(Reserved, System.StringComparison.Ordinal);
}
