using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiSliderSystemTests : EcsSystemTest
{
    private ScriptedPointer _pointer = null!;

    protected override void OnEcsSetUp()
    {
        _pointer = new ScriptedPointer();
        Root.Add(new UiSliderSystem(_pointer));
    }

    private sealed class ScriptedPointer : IPointerInputSource
    {
        public PointerInput Current;

        public PointerInput Read() => Current;
    }
}
