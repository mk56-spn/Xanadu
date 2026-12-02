namespace Xanadu.Model.Animator;

/// <summary>A number a panel value field shows and sets; <see cref="AnimatorValueFieldSystem"/> binds each.</summary>
public enum AnimatorSliderValue
{
    /// <summary>The selected joints' depth toward the viewer; keyed on release.</summary>
    Depth,

    /// <summary>The low end of the selected limited bones' turn, in degrees.</summary>
    LimitMin,

    /// <summary>The high end of the selected limited bones' turn, in degrees.</summary>
    LimitMax,
    BrushSize,
    BrushStrength,

    /// <summary>How wide a zone two bones share the selected mesh over, in pixels.</summary>
    MeshBlend,

    /// <summary>The selected effect's opacity at the playhead, in percent; keyed as it moves.</summary>
    EffectOpacity,
    TargetRadiusX,
    TargetRadiusY,
    TargetTilt,
    TargetStart,
    TargetSweep,

    /// <summary>The selected transition's fade, in seconds.</summary>
    TransitionFade,

    /// <summary>2.5D body-angle Yaw (-1..+1), turning shoulders and hips.</summary>
    BodyYaw,

    /// <summary>2.5D body-angle Lean (-1..+1), pitching the spine forward/back.</summary>
    BodyLean,

    /// <summary>2.5D body-angle Twist (-1..+1), counter-rotating shoulders vs hips.</summary>
    BodyTwist,

    /// <summary>2.5D body-angle Squash/Stretch (-1..+1), volume-preserving torso scale.</summary>
    BodySquash,
}


