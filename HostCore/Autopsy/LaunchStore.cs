using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xanadu.Core.Diagnostics;
using Xanadu.Core.Storage;

namespace Xanadu.Host.Autopsy;

/// <summary>A saved launch breakdown (<see cref="LaunchTrace"/>): one exe's last launch, process start to settled.</summary>
public sealed record LaunchRecord(
    string App, DateTime Saved, double? BeforeProcessMs, double? FirstFrameMs, double? SettledMs,
    LaunchSpan[] Spans, LaunchMark[] Marks, string? Unsettled = null, string[]? Open = null);

public sealed record LaunchMark(string Name, double Ms);

/// <summary>The one owner of launch files: <c>user://autopsy/&lt;app&gt;.launch.json</c>, replaced by each launch.</summary>
public static class LaunchStore
{
    private static string Folder => GamePaths.Full("user://autopsy");

    private const string Extension = ".launch.json";

    public static void Save(string app)
    {
        (LaunchSpan[] spans, (string Name, double Ms)[] marks) = LaunchTrace.Snapshot();
        var record = new LaunchRecord(app, DateTime.Now, LaunchTrace.BeforeProcessMs, LaunchTrace.FirstFrameMs, LaunchTrace.SettledMs,
            spans, [.. marks.Select(m => new LaunchMark(m.Name, m.Ms))], LaunchTrace.Unsettled, LaunchTrace.Open());
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, app + Extension), JsonSerializer.Serialize(record));
            Console.WriteLine($"Launch breakdown saved: ./run.sh devtools launch --dump={app}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Launch breakdown not saved: {exception.Message}");
        }
    }

    /// <summary>Every saved launch, most recent first.</summary>
    public static List<LaunchRecord> List()
    {
        if (!Directory.Exists(Folder))
            return [];
        var records = new List<LaunchRecord>();
        foreach (string file in Directory.GetFiles(Folder, "*" + Extension))
        {
            try
            {
                if (JsonSerializer.Deserialize<LaunchRecord>(File.ReadAllText(file)) is { } record)
                    records.Add(record);
            }
            catch (JsonException)
            {
            }
        }
        records.Sort((a, b) => b.Saved.CompareTo(a.Saved));
        return records;
    }
}
