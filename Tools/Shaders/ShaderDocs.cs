using Friflo.Engine.ECS;
using MoonWorks.Input;
using Xanadu.Host.Input;
using Xanadu.Logic.Docs;
using Xanadu.Screens.Docs;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The built-in docs over the shader tool, on the game's key: the backtick drops
/// them down and puts them away, Escape puts them away too. Read before the UI
/// runs, so the code gives up its keys before the backtick could be typed into it.
/// </summary>
internal sealed class ShaderDocs(EntityStore entities)
{
    private static readonly KeyCode ToggleKey = HostKeyboard.ToKeyCode(DocsLogic.Toggle)!.Value;

    public DocsOverlaySystem System { get; } = new(entities);

    /// <summary>Set by <c>--docs[=page]</c>: the docs are up from the first frame, on that page (an index across every chapter).</summary>
    public static int? StartPage { get; set; }

    private bool _tookKey;

    /// <summary>True while the docs are up, and on the frame a key put them away: nothing below reads input then.</summary>
    public bool Blocks => System.IsOpen || _tookKey;

    public void ReadKeys(Keyboard keyboard, bool terminalOpen)
    {
        _tookKey = false;
        if (StartPage is { } page)
        {
            StartPage = null;
            System.Open(page);
        }
        if (terminalOpen)
            return;

        if (keyboard.IsPressed(ToggleKey))
        {
            System.Toggle();
            _tookKey = true;
        }
        else if (System.IsOpen && keyboard.IsPressed(KeyCode.Escape))
        {
            System.Close();
            _tookKey = true;
        }
    }
}
