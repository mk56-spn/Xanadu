using System.Text.RegularExpressions;

namespace Xanadu.Slang;

public static partial class SlangShaders
{
    [GeneratedRegex(@"\[Global\]")]
    private static partial Regex GlobalMarkerRegex();

    [GeneratedRegex(@"\[\s*Translucent\s*\]")]
    private static partial Regex TranslucentRegex();

    [GeneratedRegex(@"\bItemVertex\s+deform\s*\(")]
    private static partial Regex DeformsRegex();

    [GeneratedRegex(@"vk::binding\(\s*(\d+)\s*,\s*2\s*\)")]
    private static partial Regex Binding2Regex();
}
