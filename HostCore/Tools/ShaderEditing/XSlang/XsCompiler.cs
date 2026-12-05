using System.IO;
using System.Linq;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A system's SPIR-V: one compute program, or a draw's vertex and fragment.</summary>
internal sealed record XsCompiledSystem(XsSystem System, byte[][] Spirv);

/// <summary>What the prototype hands the runtime: the program, the world's clear and flush, and every system compiled.</summary>
internal sealed record XsCompiled(XsProgram Program, byte[] Clear, byte[] Flush, XsCompiledSystem[] Systems, uint Words);

/// <summary>
/// Parses an XSlang file, writes each entry as a Slang file of its own in the temp folder and compiles it with Slang.
/// Off the frame: the editor's compile runs this.
/// </summary>
internal static class XsCompiler
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "xanadu-xslang");

    public static XsCompiled Compile(string composed)
    {
        XsProgram program = XsParser.Parse(composed);
        Directory.CreateDirectory(Folder);
        XsCompiledSystem[] systems = [.. program.Systems.AsParallel().AsOrdered()
            .Select(system => new XsCompiledSystem(system, [.. XsEntries.Of(program, system).Select(entry => Spirv(entry, system.Name))]))];
        return new XsCompiled(program, Spirv(XsEntries.Clear(program), "clear"), Spirv(XsEntries.Flush(program), "flush"), systems,
            XsEmit.Words(program));
    }

    private static byte[] Spirv(XsEntry entry, string name)
    {
        string path = Path.Combine(Folder, $"{name}-{entry.Stage}-{Guid.NewGuid():N}.slang");
        File.WriteAllText(path, entry.Source);
        try
        {
            string stage = entry.Stage switch
            {
                XsStage.Vertex => "vertex",
                XsStage.Fragment => "fragment",
                _ => "compute",
            };
            return SlangShaders.Compile(path, "main", stage);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
