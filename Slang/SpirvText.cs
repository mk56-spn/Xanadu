using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Xanadu.Slang;

/// <summary>
/// SPIR-V as text, for reading what a stack really compiled into. The disassembler is SPIRV-Tools', as the
/// glslang library Slang ships beside its compiler exports it (<c>glslang_disassembleSPIRVWithResult</c>), so nothing
/// new is installed.
/// </summary>
public static class SpirvText
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool Disassembler(IntPtr words, int count, out IntPtr text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Freer(IntPtr text);

    private static readonly Lazy<(Disassembler Run, Freer Free)?> Native = new(Load);

    /// <summary>One module's disassembly, or a comment saying why there is none.</summary>
    public static string Of(byte[] spirv)
    {
        if (Native.Value is not var (run, free))
            return "; no SPIR-V disassembler: Slang's glslang library wasn't found beside its compiler\n";
        if (spirv.Length % 4 != 0)
            return "; not SPIR-V: its length isn't whole words\n";
        GCHandle pinned = GCHandle.Alloc(spirv, GCHandleType.Pinned);
        try
        {
            if (!run(pinned.AddrOfPinnedObject(), spirv.Length / 4, out IntPtr text) || text == IntPtr.Zero)
                return "; SPIRV-Tools refused to disassemble it\n";
            string listing = Marshal.PtrToStringUTF8(text) ?? "";
            free(text);
            return Stepped(listing);
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// Every stage of a compiled stack (the fragment <see cref="SlangShaders.CompileEffectBody"/> returns), each under a
    /// banner naming it: the shade's fragment and its vertex stage, then each graph pass in plan order (a draw's two
    /// stages, a compute pass's one).
    /// </summary>
    public static string Stack(CompiledShader fragment)
    {
        var text = new StringBuilder();
        List<(string Name, CompiledShader Shader)> stages = [];
        if (fragment.Build is not { Alone: true })
            stages.Add(("shade · fragment", fragment));
        if (fragment.Vertex is { } vertex)
            stages.Add(("deform · vertex", vertex));
        foreach (CompiledPass pass in fragment.Build?.Passes ?? [])
        {
            if (pass.Drawn is { } drawn)
            {
                stages.Add(($"{pass.Name} · vertex", drawn.Vertex));
                stages.Add(($"{pass.Name} · fragment", drawn.Fragment));
            }
            else
                stages.Add(($"{pass.Name} · compute", pass.Shader));
        }

        text.Append($"; {stages.Count} stage{(stages.Count == 1 ? "" : "s")}:");
        foreach ((string name, _) in stages)
            text.Append($" {name};");
        text.Append('\n');
        foreach ((string name, CompiledShader shader) in stages)
        {
            text.Append($"\n; ════ {name} · {shader.Spirv.Length / 4:N0} words ════\n\n");
            text.Append(Of(shader.Spirv));
        }

        return text.ToString();
    }

    /// <summary>
    /// SPIRV-Tools lines its results up on column 15; an editor's indent goes in steps of four. Re-indented in steps: the
    /// header's comments flush, declarations one step in, a function's body two with its labels back at one.
    /// </summary>
    private static string Stepped(string disassembly)
    {
        var text = new StringBuilder(disassembly.Length);
        bool inFunction = false;
        foreach (string raw in disassembly.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Contains("OpFunctionEnd", StringComparison.Ordinal))
                inFunction = false;
            int steps = line.Length == 0 || raw.Length > 0 && raw[0] != ' ' ? 0
                : inFunction && !line.Contains("= OpLabel", StringComparison.Ordinal) ? 2 : 1;
            text.Append(' ', steps * 4).Append(line).Append('\n');
            if (line.Contains("= OpFunction ", StringComparison.Ordinal))
                inFunction = true;
        }

        return text.ToString();
    }

    private static (Disassembler, Freer)? Load()
    {
        foreach (string folder in SlangNative.Folders())
        {
            if (!Directory.Exists(folder))
                continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*slang-glslang*"))
            {
                if (!NativeLibrary.TryLoad(file, out IntPtr library))
                    continue;
                if (NativeLibrary.TryGetExport(library, "glslang_disassembleSPIRVWithResult", out IntPtr run)
                    && NativeLibrary.TryGetExport(library, "glslang_freeDisassembly", out IntPtr free))
                    return (Marshal.GetDelegateForFunctionPointer<Disassembler>(run), Marshal.GetDelegateForFunctionPointer<Freer>(free));
            }
        }

        return null;
    }
}
