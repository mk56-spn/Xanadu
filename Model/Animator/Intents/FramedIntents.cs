using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Model.Animator.Intents;

// Framed Mode (Easy / Pose-to-Pose) and A4 (Target-First IK + Bend Flip + Foot Plant) intents.

/// <summary>Flips the selected (or hovered) elbow/knee FABRIK bend direction in one click.</summary>
public readonly record struct FlipBend(int Bone = -1) : IIntent<FlipBend>;

/// <summary>Plants or releases canonical feet (or the selected limb) on the floor in one click.</summary>
public readonly record struct PlantFeet : IIntent<PlantFeet>;

/// <summary>Selects a pose card in the Framed Mode Pose Strip and seeks to it.</summary>
public readonly record struct SelectPoseCard(int Index) : IIntent<SelectPoseCard>;

/// <summary>Appends a new pose card right after the active card, duplicating the current pose.</summary>
public readonly record struct AddPoseCard : IIntent<AddPoseCard>;

/// <summary>Duplicates the active pose card right after it.</summary>
public readonly record struct DuplicatePoseCard : IIntent<DuplicatePoseCard>;

/// <summary>Deletes the active pose card (when more than one exists) and closes the gap.</summary>
public readonly record struct DeletePoseCard : IIntent<DeletePoseCard>;

/// <summary>Changes a pose card's hold count by <paramref name="Delta"/> frames.</summary>
public readonly record struct StepPoseHold(int Index, int Delta) : IIntent<StepPoseHold>;

/// <summary>Moves a pose card from <paramref name="From"/> to <paramref name="To"/>.</summary>
public readonly record struct ReorderPoseCard(int From, int To) : IIntent<ReorderPoseCard>;

/// <summary>Cycles the Framed Mode Pose Strip frame rate (8 → 12 → 24 fps).</summary>
public readonly record struct CyclePoseFps : IIntent<CyclePoseFps>;

/// <summary>Resets body Yaw, Lean, Twist, and Squash to neutral on the current pose.</summary>
public readonly record struct ResetBodyPose : IIntent<ResetBodyPose>;

/// <summary>Steps the selected attachment forward or backward in Framed Mode.</summary>
public readonly record struct StepPartSelection(int Delta) : IIntent<StepPartSelection>;

/// <summary>Adds a quick GPU-curved primitive to the selected part in Framed Mode.</summary>
public readonly record struct FramedAddPrimitive(XifCurvePreset Preset) : IIntent<FramedAddPrimitive>;

/// <summary>Sets or clears the <see cref="RigBridge"/> mode on the selected part.</summary>
public readonly record struct FramedSetBridge(RigBridgeKind? Kind) : IIntent<FramedSetBridge>;

/// <summary>Toggles <see cref="XifClipMask"/> ("clip to parent") on the selected part.</summary>
public readonly record struct FramedToggleClipMask : IIntent<FramedToggleClipMask>;

/// <summary>Applies a built-in shader swatch by name to the selected part.</summary>
public readonly record struct FramedApplySwatch(string SwatchName) : IIntent<FramedApplySwatch>;

/// <summary>Toggles [Fit] on the selected part's shader.</summary>
public readonly record struct FramedToggleShaderFit : IIntent<FramedToggleShaderFit>;

/// <summary>Clears the shader from the selected part.</summary>
public readonly record struct FramedClearShader : IIntent<FramedClearShader>;
