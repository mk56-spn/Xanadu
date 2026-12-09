module engine.behind;
import xanadu.filter;

// What has been drawn behind a look, as a picture the library's filters read (blurred, aberrated, split, …): its
// target's backdrop, for a fragment that `reads backdrop` (Docs/xslang/spine.md §1, Pass Epochs).
public struct Behind : IPicture
{
    /// Its colour at a screen uv; `lod` reads a blurrier mip of the backdrop pyramid.
    public float4 at(float2 uv, float lod) { return backdrop.sampleLod(uv, lod); }

    /// The target's size in pixels.
    public property float2 size { get { return screenSize; } }
}
