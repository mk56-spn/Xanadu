namespace Xanadu.Core;

/// <summary>
/// The frame rate the game is built to hold: it is a rhythm game, so input and drawing aim at 240 Hz, and a frame's
/// whole GPU cost is judged against <see cref="BudgetMs"/>, not against 60 Hz.
/// </summary>
public static class FrameTarget
{
    /// <summary>Frames a second the game aims for.</summary>
    public const int Hz = 240;

    /// <summary>What one frame may cost, in milliseconds.</summary>
    public const double BudgetMs = 1000.0 / Hz;
}
