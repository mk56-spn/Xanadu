using Xanadu.Host;

// dotnet run --project Game/Host                            -> the launcher; close the window to quit
// dotnet run --project Game/Host -- --stack=<module>        -> runs that Spine stack over the whole frame
// dotnet run --project Game/Host -- --stack=<module> --tape=<name> -> the same, on a tape the IDE saved (TAPE), then live
// dotnet run --project Game/Host -- --shot=<path.png>       -> saves frame 60 and quits (--shot-frame=<n> to pick)
// dotnet run --project Game/Host -- --resolution=1920x1080

new HostStack(HostOptions.Parse(args)).Run();
