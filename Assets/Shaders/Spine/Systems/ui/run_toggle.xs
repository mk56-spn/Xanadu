module ui.run_toggle;
use look;

// A run toggle's face (UI/Ecs/Ui/UiRunToggle.cs): a play triangle while stopped, two pause bars while running, the one
// melting into the other through their distances. Its ink is the item's colour (Modulate).
public component RunToggle {
    /// 1 running (bars), 0 stopped (triangle): where the face is heading.
    float running = 1;
    /// When `running` last changed, on the shaders' clock (`time`); the face starts from the other state there.
    float changedAt = -10;
}

/// Seconds a change takes.
public const float RunToggleMorph = 0.24;
