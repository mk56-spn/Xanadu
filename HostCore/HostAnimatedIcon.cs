using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// Renders <c>Assets/Shaders/Ui/window_icon</c> offscreen at its declared <c>[Size(w, h)]</c> (default 64x64) and hands
/// the RGBA32 pixels to <see cref="HostWindowIcon.ApplyPixels"/> <see cref="Rate"/> times a second. Each draw downloads
/// into its own buffer from a small ring, read as soon as its frame's fence has signalled, so a readback never holds up
/// the next draw and the CPU never waits on the GPU.
/// </summary>
internal sealed class HostAnimatedIcon : IDisposable
{
    public const string ShaderPath = "Assets/Shaders/Ui/window_icon";
    private const uint DefaultSize = 64;

    /// <summary>Icon updates a second. Each one is a new buffer to the compositor and a repaint in the taskbar.</summary>
    private const float Rate = 30f;

    /// <summary>Downloads in flight at once, one per frame the host lets the GPU run behind.</summary>
    private const int Slots = 3;

    private readonly IntPtr _window;
    private readonly CanvasTree _canvas;
    private readonly CanvasRenderer _renderer;
    private readonly uint _width;
    private readonly uint _height;
    private readonly Texture _target;
    private readonly TransferBuffer[] _transfers = new TransferBuffer[Slots];
    private readonly long[] _frames = new long[Slots];
    private readonly Handle _item;

    private float _nextUpdate;
    private bool _drawingThisFrame;
    private int _oldest;
    private int _pending;

    public HostAnimatedIcon(GraphicsDevice device, IntPtr window, CanvasTree canvas, CanvasRenderer renderer)
    {
        _window = window;
        _canvas = canvas;
        _renderer = renderer;
        (_width, _height) = DeclaredSize();
        _target = renderer.CreateTarget("window icon", _width, _height);
        for (int i = 0; i < Slots; i++)
            _transfers[i] = TransferBuffer.Create<byte>(device, "window icon readback", TransferBufferUsage.Download, _width * _height * 4);

        _item = canvas.CreateItem();
        canvas.AddRect(_item, new Rect2(0f, 0f, _width, _height), Colors.White);
        canvas.SetMaterial(_item, new CanvasMaterial(ShaderPath));
    }

    private static (uint Width, uint Height) DeclaredSize()
    {
        try
        {
            foreach (StackFile file in ShaderStack.Read(GamePaths.Full(ShaderPath)))
            {
                if (PreviewSize.Of(file.Text) is { } size)
                    return ((uint)size.Width, (uint)size.Height);
            }
        }
        catch
        {
            // Fall back to 64x64 if the stack folder isn't readable yet.
        }
        return (DefaultSize, DefaultSize);
    }

    /// <summary>Shows the newest finished readback, then queues the next draw when one is due and a buffer is free.</summary>
    public void BeforeRender(float seconds)
    {
        long finished = _renderer.NewestFinished();
        int ready = -1;
        while (_pending > 0 && _frames[_oldest] <= finished)
        {
            ready = _oldest;
            _oldest = (_oldest + 1) % Slots;
            _pending--;
        }
        if (ready >= 0)
            Apply(_transfers[ready]);

        if (_pending == Slots || seconds < _nextUpdate)
            return;

        _nextUpdate = Math.Max(_nextUpdate + 1f / Rate, seconds);
        _drawingThisFrame = true;
        _renderer.AddOffscreen(_item, _target);
    }

    public void AfterRender(CommandBuffer commands)
    {
        if (!_drawingThisFrame)
            return;

        _drawingThisFrame = false;
        _renderer.RemoveOffscreen(_item);

        int slot = (_oldest + _pending) % Slots;
        CopyPass copy = commands.BeginCopyPass();
        copy.DownloadFromTexture(new TextureRegion(_target), new TextureTransferInfo(_transfers[slot]));
        commands.EndCopyPass(copy);

        _frames[slot] = _renderer.FrameNumber;
        _pending++;
    }

    private unsafe void Apply(TransferBuffer transfer)
    {
        Span<byte> bytes = transfer.Map<byte>(false);
        fixed (byte* ptr = bytes)
            HostWindowIcon.ApplyPixels(_window, (IntPtr)ptr, (int)_width, (int)_height);
        transfer.Unmap();
    }

    public void Dispose()
    {
        if (_drawingThisFrame)
            _renderer.RemoveOffscreen(_item);
        _canvas.Free(_item);
        foreach (TransferBuffer transfer in _transfers)
            transfer.Dispose();
        _target.Dispose();
    }
}
