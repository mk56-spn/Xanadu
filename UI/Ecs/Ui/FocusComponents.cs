using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>The control currently holding keyboard focus.</summary>
public struct Focused : ITag;

/// <summary>A text field that was focused last frame: losing focus commits what was typed into it.</summary>
public struct WasFocused : ITag;
