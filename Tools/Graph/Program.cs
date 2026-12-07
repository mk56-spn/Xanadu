using Xanadu.Graph;

// ./run.sh graph <spec.json> --shot=<png>   -> draws the chart, saves it and quits
// ./run.sh graph <spec.json>                -> shows it in a window
// The spec format is in Tools/Graph/README.md.
string? path = Array.Find(args, arg => !arg.StartsWith("--", StringComparison.Ordinal));
if (path is null)
{
    Console.Error.WriteLine("usage: ./run.sh graph <spec.json> [--shot=<png>]  (format: Tools/Graph/README.md)");
    return 2;
}

GraphSpec spec;
try
{
    spec = GraphSpec.Load(System.IO.File.ReadAllText(path));
}
catch (Exception error) when (error is System.IO.IOException or System.Text.Json.JsonException or GraphSpecException)
{
    Console.Error.WriteLine($"graph: {path}: {error.Message}");
    return 1;
}

new GraphApp(spec, args).Run();
return 0;
