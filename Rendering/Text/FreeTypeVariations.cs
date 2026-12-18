using System.Runtime.InteropServices;
using FreeTypeSharp;

namespace Xanadu.Rendering.Text;

/// <summary>The variable-font calls FreeTypeSharp and HarfBuzzSharp don't bind.</summary>
internal static unsafe class FreeTypeVariations
{
    [StructLayout(LayoutKind.Sequential)]
    public struct VarAxis
    {
        public byte* name;
        public nint minimum, def, maximum; // FT_Fixed (16.16 in a C long)
        public nuint tag;
        public uint strid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MMVar
    {
        public uint num_axis, num_designs, num_namedstyles;
        public VarAxis* axis;
        public void* namedstyle;
    }

    /// <summary>FT_BitmapGlyphRec: what FT_Glyph_To_Bitmap turns a glyph into.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapGlyph
    {
        public FT_GlyphRec_ root;
        public int left, top;
        public FT_Bitmap_ bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HbVariation
    {
        public uint Tag;
        public float Value;
    }

    [DllImport("freetype")]
    public static extern int FT_Get_MM_Var(FT_FaceRec_* face, MMVar** master);

    [DllImport("freetype")]
    public static extern int FT_Done_MM_Var(FT_LibraryRec_* library, MMVar* master);

    [DllImport("freetype")]
    public static extern int FT_Set_Var_Design_Coordinates(FT_FaceRec_* face, uint count, nint* coords);

    [DllImport("libHarfBuzzSharp")]
    public static extern void hb_font_set_variations(IntPtr font, HbVariation* variations, uint length);
}
