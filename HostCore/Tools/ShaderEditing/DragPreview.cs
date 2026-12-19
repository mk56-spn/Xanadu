using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the preview shows while a handle is dragged: the shader compiled with every draggable number
/// as a uniform (<see cref="SlangDragLift"/>), so a pull only writes values and never waits on Slang.
/// It is compiled ahead, after each compile that leaves the text changed in more than those numbers,
/// so a grab is instant too. Letting go hands the preview back to the text's own compile.
/// </summary>
/// <param name="lift">The shader's open text with its draggable numbers lifted.</param>
/// <param name="compose">The whole source with that text in the open file's place.</param>
internal sealed class DragPreview(IEditorPreview view, EditorTuning tuning, Func<SlangDragLift> lift, Func<string, string> compose)
{
    private (string Source, Task<PreviewBuild?> Build)? _variant;
    private IReadOnlyList<LiftedValue> _values = [];
    private int _warmed = -1;
    private bool _shown, _released;

    /// <summary>A handle is held and the variant can serve it: the text needn't compile meanwhile.</summary>
    public bool Holds { get; private set; }

    private bool Failed => _variant is { Build: { IsCompleted: true, Result: null } };

    /// <summary>Compiles the variant for this version of the text, off the frame, unless the last one still fits.</summary>
    public void Warm(int version)
    {
        if (version == _warmed || _variant is { Build.IsCompleted: false })
            return;
        _warmed = version;
        Start(lift());
    }

    /// <summary>A handle was taken, the text not yet changed by it.</summary>
    public void Grab()
    {
        SlangDragLift lifted = lift();
        if (!Start(lifted) || Failed)
            return;
        _values = lifted.Values;
        tuning.Hold(_values.ToDictionary(value => value.Uniform, value => value.Value));
        (Holds, _shown, _released) = (true, false, false);
    }

    /// <summary>The held handle's new value, as the text now has it.</summary>
    public void Set(int chain, string parameter, float[] value)
    {
        if (Holds && _values.FirstOrDefault(own => own.Chain == chain && own.Parameter == parameter) is { } lifted)
            tuning.Hold(lifted.Uniform, value);
    }

    public void LetGo()
    {
        _released |= Holds && _shown;
        Holds = false;
    }

    /// <summary>Once a frame while held: puts the variant on the preview as soon as it is there.</summary>
    public void Show()
    {
        if (_shown || _variant is not { Build: { IsCompleted: true, Result: { } build } })
            return;
        view.Show(build);
        _shown = true;
    }

    /// <summary>The preview now shows a compile of the text itself.</summary>
    public void Replaced()
    {
        _shown = false;
        if (!Holds)
            tuning.Hold([]);
    }

    /// <summary>True once after a drag that showed the variant ends: the text has to be compiled and shown again.</summary>
    public bool TakeReleased()
    {
        bool released = _released;
        _released = false;
        return released;
    }

    /// <summary>Starts the variant unless it is the one there already; false when there is nothing to drag.</summary>
    private bool Start(SlangDragLift lifted)
    {
        if (lifted.Values.Count == 0)
            return false;
        string source;
        try
        {
            source = compose(lifted.Text);
        }
        catch (Exception)
        {
            return false; // A stack that doesn't compose; the text's own compile says why.
        }

        if (_variant?.Source != source)
        {
            _variant = (source, Task.Run(() =>
            {
                try
                {
                    return view.Compile(source);
                }
                catch (Exception)
                {
                    return null; // A shape somewhere a uniform can't go: drags compile the text as it changes.
                }
            }));
        }

        return true;
    }
}
