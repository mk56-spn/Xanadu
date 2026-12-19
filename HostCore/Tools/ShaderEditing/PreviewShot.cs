using System.IO;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Rendering;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One PNG of a session's preview, the stack alone (no handles, notes or buttons over it). <see cref="Start"/> picks
/// the picture in the update: a stack with its own <c>[Target]</c> is read at that size; a paused one as the square
/// holds it; a running one draws its frame into a target of the shot's own (<see cref="PreviewRun.Capture"/>), at the
/// square's size or scaled up to <see cref="LargeWidth"/> wide, at the same clock time. The draw then copies it out
/// (<see cref="Record"/>), and once the GPU is done (<see cref="Collect"/>) it is written off the frame.
/// </summary>
internal sealed class PreviewShot(CanvasRenderer renderer, string stack, string? path) : IDisposable
{
    /// <summary>A large shot's width, its height the square's aspect.</summary>
    public const int LargeWidth = 3840;

    /// <summary>Where shots go when no path is given.</summary>
    private const string Folder = "user://shader-shots";

    private Texture? _own;
    private Handle _ownShown;
    private (Texture Texture, Rect2 Region)? _read;
    private TransferBuffer? _transfer;
    private Task<string>? _written;

    /// <summary>What the bar says once written (or why not); null while under way.</summary>
    public string? Status => _written is { IsCompleted: true } done ? done.IsFaulted ? "PNG not saved: " + done.Exception!.InnerException!.Message : done.Result : null;

    /// <summary>Whether writing it failed, once <see cref="Status"/> says.</summary>
    public bool Failed => _written is { IsFaulted: true };

    /// <summary>Whether its picture is picked and waits for the draw to copy it.</summary>
    public bool Waiting => _read is not null && _transfer is null;

    /// <summary>
    /// Picks the picture: false when it can't be had this frame (paused frames are being run), so it is asked again
    /// next frame. <paramref name="box"/> is the square, in stage pixels (the frame's own).
    /// </summary>
    public bool Start(EffectPreview effect, Rect2 box, bool large)
    {
        if (effect.TargetTexture is { } sized)
        {
            _read = (sized, new Rect2(0, 0, sized.Width, sized.Height));
            return true;
        }

        if (box.Size.X < 1 || box.Size.Y < 1)
            return false;
        if (!large && effect.Canvas.Held is var (held, region))
        {
            _read = (held, Within(region, held));
            return true;
        }

        // At the square's size the frame is drawn where it shows, into a frame-sized target, as a paused one is; a large
        // one is scaled up from the square's corner into a target of its own size.
        float scale = large ? LargeWidth / box.Size.X : 1;
        _own = large ? renderer.CreateTarget("preview shot", LargeWidth, (uint)MathF.Round(box.Size.Y * scale)) : renderer.CreateTarget("preview shot");
        _ownShown = renderer.Shown(_own);
        var frame = new Vector2(_own.Width, _own.Height);
        Transform2D place = large ? new Transform2D(scale, 0, 0, scale, -box.Position.X * scale, -box.Position.Y * scale) : Transform2D.Identity;
        Rect2 uv = large ? new Rect2(0, 0, 1, 1) : new Rect2(box.Position / frame, box.Size / frame);
        if (!effect.Canvas.Capture(_own, _ownShown, uv, place))
        {
            Release();
            return false;
        }

        _read = (_own, large ? new Rect2(Vector2.Zero, frame) : Within(box, _own));
        return true;
    }

    /// <summary>In the draw, after the canvas: copies the picture out of its texture.</summary>
    public void Record(CommandBuffer commands)
    {
        if (_read is not var (texture, region) || _transfer is not null)
            return;
        _transfer = TransferBuffer.Create<byte>(commands.Device, TransferBufferUsage.Download, (uint)(region.Size.X * region.Size.Y * 4));
        CopyPass copy = commands.BeginCopyPass();
        copy.DownloadFromTexture(new TextureRegion(texture)
        {
            X = (uint)region.Position.X, Y = (uint)region.Position.Y, W = (uint)region.Size.X, H = (uint)region.Size.Y,
        }, new TextureTransferInfo(_transfer));
        commands.EndCopyPass(copy);
    }

    /// <summary>Once the GPU finished the frame that copied it: the pixels taken, and written as a PNG off the frame.</summary>
    public void Collect()
    {
        if (_transfer is null || _written is not null || _read is not var (_, region))
            return;
        byte[] pixels = _transfer.Map<byte>(false).ToArray();
        _transfer.Unmap();
        (int width, int height) = ((int)region.Size.X, (int)region.Size.Y);
        _written = Task.Run(() => Write(Screenshot.Png(pixels, width, height)));
    }

    /// <summary>Writes the PNG where it was asked, or into <see cref="Folder"/> as the stack's name and the time.</summary>
    private string Write(byte[] png)
    {
        string file = path ?? Path.Combine(GamePaths.Full(Folder), $"{Path.GetFileName(stack)}-{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, png);
        Console.WriteLine($"Saved {file}");
        string shown = path ?? $"{Folder}/{Path.GetFileName(file)}";
        return $"PNG saved ({(int)_read!.Value.Region.Size.X}×{(int)_read.Value.Region.Size.Y}): {shown}";
    }

    /// <summary><paramref name="region"/> in whole pixels, inside <paramref name="texture"/>.</summary>
    private static Rect2 Within(Rect2 region, Texture texture)
    {
        float x = Math.Clamp(MathF.Round(region.Position.X), 0, texture.Width - 1);
        float y = Math.Clamp(MathF.Round(region.Position.Y), 0, texture.Height - 1);
        float w = Math.Clamp(MathF.Round(region.Size.X), 1, texture.Width - x);
        float h = Math.Clamp(MathF.Round(region.Size.Y), 1, texture.Height - y);
        return new Rect2(x, y, w, h);
    }

    private void Release()
    {
        if (_own is null)
            return;
        renderer.Textures.Remove(_ownShown.Id);
        _own.Dispose();
        _own = null;
    }

    /// <summary>After the frame that drew it is finished (it is, once <see cref="Status"/> is), or when the session closes.</summary>
    public void Dispose()
    {
        Release();
        _transfer?.Dispose();
        _transfer = null;
    }
}
