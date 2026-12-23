using System.Collections.Generic;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Rendering;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Manual's example, running in a world of its own beside its code: compiled off the main thread when its page opens,
/// drawn where the page has it, cut off at the page's edge, and still while the Manual isn't shown.
/// </summary>
internal sealed class ManualStage : IDisposable
{
    private readonly Handle _edge, _item;
    private readonly SpineStage _stage;
    private readonly Dictionary<string, Task<SpinePlan>> _plans = [];
    private string? _shown, _wanted;
    private float _time;
    private bool _runs;

    public ManualStage(CanvasRenderer renderer, Handle root, int z)
    {
        ICanvasServer canvas = CanvasServer.Current;
        _edge = canvas.CreateItem();
        canvas.SetParent(_edge, root);
        canvas.SetZIndex(_edge, z);
        canvas.SetClip(_edge, true);
        _item = canvas.CreateItem();
        canvas.SetParent(_item, _edge);
        _stage = new SpineStage(renderer, _item, "manual example") { Muted = true };
    }

    /// <summary>Why the example isn't running; null while it is, or is still being compiled.</summary>
    public string? Problem { get; private set; }

    public bool Paused { get; set; }

    /// <summary>What the dragged number is now.</summary>
    public float Dragged { get; set; }

    /// <summary>Once a frame: <paramref name="program"/> runs in <paramref name="place"/>, cut off outside <paramref name="page"/>; hidden without either.</summary>
    public void Update(string? name, ManualProgram? program, Rect2? place, Rect2 page, MoonWorks.Input.Inputs inputs, Vector2 pointer, bool over, float delta)
    {
        _runs = false;
        if (name != _wanted)
            (_wanted, Problem, _time) = (name, null, 0);
        CanvasServer.Current.SetVisible(_edge, place is not null && name is not null && _shown == name);
        if (name is null || program is null || place is not { } area)
            return;
        if (!_plans.TryGetValue(name, out Task<SpinePlan>? compiling))
            _plans[name] = compiling = Task.Run(program.Compile);
        if (!compiling.IsCompleted)
            return;
        if (compiling.IsFaulted)
        {
            Problem = compiling.Exception!.InnerException!.Message;
            return;
        }
        if (_shown != name)
        {
            _stage.Show(compiling.Result, keep: false);
            _shown = name;
        }
        CanvasServer.Current.SetCustomRect(_edge, true, page);
        _stage.Place(area);
        if (!Paused)
            _time += delta;
        _stage.UseClock(_time);
        bool on = over && area.HasPoint(pointer);
        _stage.Play(inputs, pointer, keys: on, buttons: on);
        _runs = !Paused;
        Problem = _stage.Fault;
    }

    /// <summary>From its first frame again.</summary>
    public void Restart()
    {
        _time = 0;
        _stage.Restart();
    }

    public void Render(CommandBuffer commands)
    {
        if (!_runs || _stage.World is null)
            return;
        _stage.UpdateHost();
        _stage.Run(commands, _stage.LiveFrame() with { Tunes = [new SpineTune(ManualProgram.Dragged, new Vector4(Dragged))] });
    }

    public void Dispose()
    {
        _stage.Dispose();
        CanvasServer.Current.Free(_item);
        CanvasServer.Current.Free(_edge);
    }
}
