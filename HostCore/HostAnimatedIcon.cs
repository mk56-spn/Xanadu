using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// Renders <c>Assets/Shaders/Ui/window_icon</c> offscreen at its declared
/// <c>[Size(w, h)]</c> (default 64x64) and feeds the RGBA32 pixels to
/// <see cref="HostWindowIcon.ApplyPixels"/> at ~8 FPS via async GPU readback
/// with zero CPU/GPU sync stalls.
/// </summary>
internal sealed class HostAnimatedIcon : IDisposable
{
    public const string ShaderPath = "Assets/Shaders/Ui/window_icon";
    private const uint DefaultSize = 64;
    private const float IntervalSeconds = 1f / 8f;
    private const int SafeReadbackDelayFrames = 3;

    private readonly IntPtr _window;
    private readonly CanvasTree _canvas;
    private readonly CanvasRenderer _renderer;
    private readonly uint _width;
    private readonly uint _height;
    private readonly Texture _target;
    private readonly TransferBuffer _transfer;
    private readonly Handle _item;

    private float _nextUpdate;
    private bool _drawingThisFrame;
    private bool _downloadPending;
    private int _downloadFrame;

    public HostAnimatedIcon(GraphicsDevice device, IntPtr window, CanvasTree canvas, CanvasRenderer renderer)
    {
        _window = window;
        _canvas = canvas;
        _renderer = renderer;
        (_width, _height) = DeclaredSize();
        _target = renderer.CreateTarget("window icon", _width, _height);
        _transfer = TransferBuffer.Create<byte>(device, "window icon readback", TransferBufferUsage.Download, _width * _height * 4);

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

    public unsafe void BeforeRender(float seconds, int frame)
    {
        if (_downloadPending && frame - _downloadFrame >= SafeReadbackDelayFrames)
        {
            _downloadPending = false;
            Span<byte> bytes = _transfer.Map<byte>(false);
            fixed (byte* ptr = bytes)
                HostWindowIcon.ApplyPixels(_window, (IntPtr)ptr, (int)_width, (int)_height);
            _transfer.Unmap();
        }

        if (_downloadPending || seconds < _nextUpdate)
            return;

        _nextUpdate = seconds + IntervalSeconds;
        _drawingThisFrame = true;
        _renderer.AddOffscreen(_item, _target);
    }

    public void AfterRender(CommandBuffer commands, int frame)
    {
        if (!_drawingThisFrame)
            return;

        _drawingThisFrame = false;
        _renderer.RemoveOffscreen(_item);

        CopyPass copy = commands.BeginCopyPass();
        copy.DownloadFromTexture(new TextureRegion(_target), new TextureTransferInfo(_transfer));
        commands.EndCopyPass(copy);

        _downloadPending = true;
        _downloadFrame = frame;
    }

    public void Dispose()
    {
        if (_drawingThisFrame)
            _renderer.RemoveOffscreen(_item);
        _canvas.Free(_item);
        _transfer.Dispose();
        _target.Dispose();
    }
}
