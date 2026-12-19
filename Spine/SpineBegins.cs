using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Spine;

/// <summary>
/// Which of a frame list's beginning steps a frame runs (Docs/xslang/frame-lists.md §7): none once the world has begun.
/// On its first frame, the first values' step, and the <c>Start</c> of every module the world has not had: all of them in
/// a new world (<see cref="Had"/> empty), those an edit added in one carried in or put back.
/// </summary>
internal readonly record struct SpineBegins(bool First, IReadOnlyList<string> Had)
{
    public static readonly SpineBegins None = new(false, []);

    public bool Runs(SpineStart step) => First && (step.Module is not { } module || !Had.Contains(module));
}
