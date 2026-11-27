using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Projects backing text-field values into drawable ECS text.</summary>
public sealed class TextFieldSystem : QuerySystem<TextField, Text, FillColor>
{

    protected override void OnUpdate()
    {
        Query.EachEntity(new SyncFields(CommandBuffer));
    }

    private readonly record struct SyncFields(CommandBuffer Buffer) : IEachEntity<TextField, Text, FillColor>
    {
        public void Execute(ref TextField field, ref Text text, ref FillColor fill, int id)
        {
            // Focus and greying out are the field role's own looks on the GPU (UiNodePaint).
            Color target = field.Fill ?? UiRole.Field;
            if (fill.Value != target)
            {
                fill.Value = target;
                Buffer.AddTag<Dirty>(id);
            }

            if (text.Value == field.Value)
                return;

            text.Value = field.Value;
            Buffer.AddTag<Dirty>(id);
        }
    }
}
