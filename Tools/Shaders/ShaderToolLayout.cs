using System.Collections.Generic;
using System.Numerics;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Screens.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Tools.Shaders;

/// <summary>The three mutually-exclusive centre views in the shader IDE header.</summary>
internal enum ShaderViewMode { Code, Graph, Spirv }

/// <summary>
/// The shader tool's frame: the whole window is the IDE's own Spine world's (<see cref="IdeArea"/>, <see cref="GameBarSystem"/>).
/// Its page draws the masthead and every panel (Assets/Shaders/Spine/ide/page.xs), and says where the panels the host still
/// draws go. Each of those is a node on the layer, boxed where the world laid its slot out and hidden while the page doesn't
/// show it: the game's picture (<see cref="Preview"/>), the code, the inspector's problems and values, and DATA's image.
/// The paper behind it all is what the window is cleared to. What the masthead says is <see cref="Head"/>.
/// </summary>
internal sealed class ShaderToolLayout
{
    private const float StatusHeight = 28;

    /// <summary>Each IDE slot's node (<see cref="IdeSlot"/>), placed by <see cref="GameBarSystem"/>.</summary>
    private readonly UiNode?[] _slots = new UiNode?[IdeSlot.Count];

    public UiNode CodeSlot, BarSlot, SideSlot, DividerSlot, Preview, IdeArea, IdeCatch, DataSlot;

    /// <summary>What the page's masthead and title say, passed to the world each frame.</summary>
    public IdeHeadRow Head;

    public ShaderToolLayout(EntityStore entities, bool graph)
    {
        ShowView(graph ? ShaderViewMode.Graph : ShaderViewMode.Code);
        UiNode ui = UiNode.Layer(entities, default, UiLayers.Base, null, UiStage.Full).Theme(UiThemes.Tools);
        IdeArea = ui.Rect(new Color(0, 0, 0, 0)).Cover().With(new PointerAt()).Input();
        _slots[IdeSlot.Viewport] = Preview = Floating(ui);
        UiNode code = Floating(ui);
        _slots[IdeSlot.Code] = code;
        CodeSlot = code.Column().Grow().Cross(StackCrossAlignment.Stretch);
        BarSlot = code.Column().Height(StatusHeight).Cross(StackCrossAlignment.Stretch);
        DividerSlot = code.Column().Width(0).Hidden();
        UiNode inspect = Floating(ui).Solid();
        _slots[IdeSlot.Inspect] = inspect;
        SideSlot = inspect.Column().Grow().Cross(StackCrossAlignment.Stretch);
        _slots[IdeSlot.Data] = DataSlot = Floating(ui).Solid();
        // While the IDE's world holds the pointer (a menu, a drag), it is the world's wherever it is: this takes it from what lies under.
        IdeCatch = UiNode.Layer(entities, default, UiLayers.ShaderIdeCatch, null, UiStage.Full)
            .Rect(new Color(0, 0, 0, 0)).Cover().With(new PointerAt()).Input().Hidden();
    }

    /// <summary>A panel of the host's on the layer, out of the shell's layout: hidden until the world places its slot.</summary>
    private static UiNode Floating(UiNode layer) =>
        layer.Column().IgnoreLayout().Cross(StackCrossAlignment.Stretch).Clip().Hidden();

    /// <summary>Slot <paramref name="slot"/>'s node (<see cref="IdeSlot"/>).</summary>
    public UiNode? Slot(int slot) => _slots[slot];

    /// <summary>The panels the host asked to bring forward, for the world (<see cref="GameBarSystem"/> passes them on).</summary>
    public Queue<int> Shows { get; } = new();

    /// <summary>Names the open stack in the title.</summary>
    public void ShowStack(string name) => Head.Stack(name);

    /// <summary>Whether SAVE and REVERT have something to do; what the disk refused before is no longer said.</summary>
    public void ShowSaved(bool changed)
    {
        Head.Flags = changed ? Head.Flags | IdeHeadRow.Unsaved : Head.Flags & ~IdeHeadRow.Unsaved;
        Head.Note("");
    }

    /// <summary>Under the title: what the disk refused, until the code is next compared with the saved one.</summary>
    public void ShowRefusal(string words) => Head.Note(words);

    /// <summary>Lights Code, Graph or SPIR-V beside the title.</summary>
    public void ShowView(ShaderViewMode mode) =>
        Head.Flags = (Head.Flags & ~(IdeHeadRow.Graph | IdeHeadRow.Spirv))
            | mode switch { ShaderViewMode.Graph => IdeHeadRow.Graph, ShaderViewMode.Spirv => IdeHeadRow.Spirv, _ => 0 };

    /// <summary>Asks the world to bring <paramref name="panel"/>'s tab forward.</summary>
    public void Show(ToolCommand panel) => Shows.Enqueue(SlotOf(panel));

    private static int SlotOf(ToolCommand panel) => panel switch
    {
        ToolCommand.Explorer => IdeSlot.Explorer,
        ToolCommand.Resources => IdeSlot.Resources,
        ToolCommand.Perf => IdeSlot.Perf,
        ToolCommand.Output => IdeSlot.Output,
        ToolCommand.Timeline => IdeSlot.Timeline,
        _ => IdeSlot.Data,
    };
}
