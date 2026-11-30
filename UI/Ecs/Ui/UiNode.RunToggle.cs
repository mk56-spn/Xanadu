using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A run toggle: a square button whose face is drawn by a shader (Assets/Shaders/Ui/run_toggle), a play triangle while
/// stopped and two pause bars while running, the one turning into the other when the state changes.
/// </summary>
public readonly partial struct UiNode
{
    private const string RunToggleShader = "Assets/Shaders/Ui/run_toggle";

    /// <summary>The face's share of the button's side.</summary>
    private const float RunToggleFace = 0.6f;

    /// <summary>A run toggle <paramref name="side"/> pixels square, showing <paramref name="running"/> with no change playing.</summary>
    public UiNode RunToggle(bool running, float side = UiTheme.ButtonHeight)
    {
        UiNode button = Button("", UiType.Small).Size(side, side);
        var face = new CanvasMaterial(RunToggleShader);
        face.Set("running", running ? 1f : 0f);
        button.Rect(UiRole.Text, size: new Vector2(side * RunToggleFace)).Anchor(new Vector2(0.5f, 0.5f)).With(new UiMaterial(face));
        return button;
    }

    /// <summary>
    /// Turns a <see cref="RunToggle"/> to <paramref name="running"/>, the change starting at <paramref name="seconds"/>
    /// on the shaders' clock; nothing when it is already there.
    /// </summary>
    public UiNode Running(bool running, float seconds)
    {
        if (IsNull)
            return this;
        foreach (Entity child in _entity.ChildEntities)
        {
            if (!child.TryGetComponent(out UiMaterial face) || face.Material.Shader != RunToggleShader)
                continue;
            float wanted = running ? 1f : 0f;
            if (face.Material.Get("running", new Vector4(-1)).X == wanted)
                return this;
            face.Material.Set("running", wanted);
            face.Material.Set("changedAt", seconds);
        }

        return this;
    }
}
