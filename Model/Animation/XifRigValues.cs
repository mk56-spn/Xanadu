using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// The rig values <see cref="XifDrawer"/> hands every shaded part, chain and cloth's shader, all named <c>xif_</c> so
/// the shader inspector leaves them out of manual editing. The rig stack works the bone's angle and depth and the
/// rig's facing out on the GPU and sets them over a placed draw's values (shade.slang); the host sets the clip's time.
/// </summary>
public static class XifRigValues
{
    public const string DepthName = "xif_depth";
    public const string FacingName = "xif_facing";
    public const string BoneAngleName = "xif_bone_angle";
    public const string SpeedName = "xif_speed";
    public const string TimeName = "xif_time";

    /// <summary>Starts every <c>xif_</c> value of the run at rest, at <paramref name="time"/> into the clip.</summary>
    public static void Apply(IRectCanvas canvas, float time)
    {
        canvas.SetShaderValue(DepthName, Vector4.Zero, 1);
        canvas.SetShaderValue(FacingName, Vector4.Zero, 1);
        canvas.SetShaderValue(BoneAngleName, Vector4.Zero, 1);
        canvas.SetShaderValue(SpeedName, Vector4.Zero, 2);
        canvas.SetShaderValue(TimeName, new Vector4(time, 0f, 0f, 0f), 1);
    }
}
