using NUnit.Framework;
using Xanadu.Core.Rendering;
using Xanadu.Core.Rendering.Rhythm;

namespace Xanadu.Slang.Tests;

/// <summary>Declares the game's rhythm globals once for every test here, as each exe does at start-up.</summary>
[SetUpFixture]
public sealed class RhythmGlobalsSetUp
{
    [OneTimeSetUp]
    public void Declare()
    {
        RhythmGlobals.Declare();
        // The host's font field and Unicode lookup table (Rendering/Text/ShaderFont.cs): the names are enough to compile against.
        ShaderGlobals.Declare("fontField", sizeof(uint));
        ShaderGlobals.Declare("fontGlyphs", sizeof(uint));
        ShaderGlobals.Declare("fontKerning", sizeof(uint));
        // The host's input (UI/Systems/Input/ShaderInput.cs).
        ShaderGlobals.Declare("inputFrame", 64);
        // The host's glyph fields (Rendering/Text/HostWords.cs).
        ShaderGlobals.Declare("wordFields", sizeof(uint));
        ShippedLibrary.UseForCompiling();
    }
}
