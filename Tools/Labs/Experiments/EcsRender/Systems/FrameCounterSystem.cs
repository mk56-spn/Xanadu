using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Labs.Experiments.EcsRender.Systems;

/// <summary>Counts frames, and says how many on the <see cref="FrameCount"/> label.</summary>
internal sealed class FrameCounterSystem : QuerySystem<Text>
{
    private long _frames;

    public FrameCounterSystem() => Filter.AllTags(Tags.Get<FrameCount>());

    protected override void OnUpdate()
    {
        string said = $"frame {++_frames:N0}";
        foreach (var (texts, entities) in Query.Chunks)
        {
            Span<Text> text = texts.Span;
            for (int i = 0; i < entities.Length; i++)
                text[i].Value = said;
        }
    }
}
