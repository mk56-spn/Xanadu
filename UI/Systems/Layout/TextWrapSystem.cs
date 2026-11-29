using System.Collections.Generic;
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
    private const int Kept = 1024;

    /// <summary>Heights already worked out: wrapping builds a string a word at a time, and most labels never change.</summary>
    private readonly Dictionary<(string Text, int Size, float Width), float> _heights = [];

    public TextWrapSystem() => Filter.AllTags(Tags.Get<TextWrap>());

    protected override void OnUpdate()
    {
        if (_heights.Count > Kept)
            _heights.Clear();
        Query.Each(new Wrap(_heights));
    }

    private readonly struct Wrap(Dictionary<(string Text, int Size, float Width), float> heights) : IEach<Text, TextStyle, Laid, UiFlex>
    {
        public void Execute(ref Text text, ref TextStyle style, ref Laid laid, ref UiFlex flex)
        {
            float width = laid.Box.Size.X;
            if (width <= 0)
            {
                flex.Natural.Y = 0;
                return;
            }

            var key = (text.Value, style.FontSize, width);
            if (!heights.TryGetValue(key, out float height))
                heights[key] = height = UiTextFit.WrappedHeight(text.Value, style.FontSize, width);
            flex.Natural.Y = height;
        }
    }
}
