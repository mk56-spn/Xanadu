using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Layout;

/// <summary>
/// Makes each wrapped label ask to be as tall as its lines at the width layout gave it (its <see cref="Laid"/> box, read
/// back from the GPU): layout then fits its stack round the new height.
/// </summary>
public sealed class TextWrapSystem : QuerySystem<Text, TextStyle, Laid, UiFlex>
{
    public TextWrapSystem() => Filter.AllTags(Tags.Get<TextWrap>());

    protected override void OnUpdate() => Query.Each(new Wrap());

    private readonly struct Wrap : IEach<Text, TextStyle, Laid, UiFlex>
    {
        public void Execute(ref Text text, ref TextStyle style, ref Laid laid, ref UiFlex flex)
        {
            float width = laid.Box.Size.X;
            flex.Natural.Y = width > 0 ? UiTextFit.WrappedHeight(text.Value, style.FontSize, width) : 0;
        }
    }
}
