using Xanadu.Bench;
using Xanadu.Slang;

// dotnet run --project Tools/Bench -- <spec.json> --out=<folder>
//   -> results.json, graph.json (a Tools/Graph spec) and last.png in the folder. Format: Tools/Bench/README.md.
string? path = Array.Find(args, arg => !arg.StartsWith("--", StringComparison.Ordinal));
string? folder = Array.Find(args, arg => arg.StartsWith("--out=", StringComparison.Ordinal))?["--out=".Length..];
if (path is null || folder is null)
{
    Console.Error.WriteLine("usage: dotnet run --project Tools/Bench -- <spec.json> --out=<folder>  (format: Tools/Bench/README.md)");
    return 2;
}

BenchSpec spec;
try
{
    spec = BenchSpec.Load(System.IO.File.ReadAllText(path));
}
catch (Exception error) when (error is System.IO.IOException or System.Text.Json.JsonException or BenchSpecException)
{
    Console.Error.WriteLine($"bench: {path}: {error.Message}");
    return 1;
}

folder = System.IO.Path.GetFullPath(folder);
System.IO.Directory.CreateDirectory(folder);
// Before anything compiles: every entry of every stack is timed from here on.
AutoLaps.On = true;
// The game's files hooked in, as every app does: a plan's buffer pools load their data files (fonts) through them.
Xanadu.Storage.GameFiles.Install();
new BenchApp(spec, folder).Run();
return Environment.ExitCode;
