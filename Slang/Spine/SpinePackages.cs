using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>Finds and reads the <c>package.xsp</c> manifests under the shader search folders.</summary>
internal static class SpinePackages
{
    public static IReadOnlyList<PackageManifest> Load(IEnumerable<string> directories)
    {
        var found = new List<PackageManifest>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string directory in directories)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                continue;
            string root = Path.GetFullPath(directory);
            foreach (string path in Directory.EnumerateFiles(root, PackageManifests.FileName, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string full = Path.GetFullPath(path);
                if (!seen.Add(full))
                    continue;
                string label = Path.GetRelativePath(root, full).Replace('\\', '/');
                found.Add(PackageManifests.Parse(File.ReadAllText(full), label));
            }
        }
        return found;
    }
}
