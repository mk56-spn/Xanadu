using Xanadu.Host;

// dotnet run --project Host                         -> window on the profiles screen; close it to quit
// dotnet run --project Host -- --demo               -> plays a level made in memory (notes on the beat)
// dotnet run --project Host -- --demo --auto        -> the same, played perfectly by itself
// dotnet run --project Host -- --demo --editor      -> the demo level open in the editor
// dotnet run --project Host -- --play[=<name>]      -> plays the first saved level (whose name or file contains <name>)
// dotnet run --project Host -- --shot=<path.png>    -> saves frame 60 and quits (--shot-frame=<n> to pick)
// dotnet run --project Host -- --resolution=1920x1080
// dotnet run --project Host -- --scene=<name>       -> starts on that screen (a SceneKind name)
// dotnet run --project Host -- --stack=<module>     -> runs that Spine stack over the whole frame (launcher/launcher)
// dotnet run --project Host -- --stack=<module> --tape=<name> -> the same, on a tape the IDE saved (TAPE), then live

HostOptions options = HostOptions.Parse(args);
if (options.Stack is not null)
    new HostStack(options).Run();
else
    new HostGame(options).Run();
