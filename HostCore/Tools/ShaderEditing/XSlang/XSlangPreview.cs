using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using MoonWorks.Input;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The XSlang prototype in the shader editor (Docs/xslang/README.md): a stack whose file starts with
/// <c>// xslang</c> gets this preview instead of <see cref="EffectPreview"/>. It takes the editor's text, compiles it with
/// <see cref="XsCompiler"/>, runs it with its own <see cref="XsRuntime"/> into a texture of its own and shows that in the
/// preview box. The rest of the editor (lint, graph, inspector) still runs beside it and knows nothing of XSlang.
/// </summary>
internal sealed class XSlangPreview : IEditorPreview
{
    /// <summary>The screen the program draws into.</summary>
    private const uint Width = 1280, Height = 720;
    private const TextureFormat Format = TextureFormat.R8G8B8A8Unorm;

    private readonly CanvasRenderer _renderer;
    private readonly GraphicsDevice _device;
    private readonly Texture _screen;
    private readonly Handle _shown, _display;
    private readonly string _label;
    private XsRuntime? _runtime;
    private Rect2 _area;
    private Vector4 _camera = new(0, 0, 1, 0);
    private float _time, _dt;

    /// <summary>Where the host says what it heard from the outboxes.</summary>
    private readonly Action<string> _say;

    /// <summary>The inboxes' rows for the next frame, as words: the Key rows of the keys pressed and let go.</summary>
    private readonly Dictionary<string, List<uint[]>> _inbox = new() { ["Key"] = [] };

    private static readonly ScanCode[] Keys = Enum.GetValues<ScanCode>();
    private float _saidAt = float.NegativeInfinity;

    /// <summary>Whether a stack's files are an XSlang program.</summary>
    public static bool Claims(IReadOnlyList<StackFile> files)
    {
        foreach (StackFile file in files)
        {
            if (XsParser.Claims(file.Text))
                return true;
        }

        return false;
    }

    public XSlangPreview(CanvasRenderer renderer, Handle host, string label, Action<string> say)
    {
        (_renderer, _label, _say) = (renderer, label, say);
        _device = renderer.Pipelines.Device;
        _screen = Texture.Create2D(_device, "xslang screen", Width, Height, Format,
            TextureUsageFlags.Sampler | TextureUsageFlags.ColorTarget | TextureUsageFlags.ComputeStorageWrite);
        _shown = renderer.Shown(_screen);
        _display = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_display, host);
    }

    public string Label => _label;

    public IEnumerable<(string Name, string Type, string? Note)> Provided =>
    [
        ("frame", "XsFrame", "time, dt (seconds) and size (pixels) of this frame"),
        ("screen", "image", "the picture in the preview: pixel systems write it, merge draws into it"),
    ];

    public string[] Help =>
    [
        "XSlang prototype: component, tag, group, system … each, spawn/add/despawn, raster, merge, inbox/outbox, emit",
        "frame (time, dt, size) and screen are built in; the host fills inbox Key { uint code; uint down; float at; }",
    ];

    public PreviewBuild Compile(string source)
    {
        XsCompiled compiled = XsCompiler.Compile(source);
        foreach (XsChannel inbox in compiled.Program.Channels.Where(channel => channel.Inbox))
        {
            if (inbox.Name != "Key" || string.Join(" ", inbox.Fields.Select(field => $"{field.Type} {field.Name}")) != "uint code uint down float at")
                throw new InvalidOperationException($"{compiled.Program.Label}: error: the prototype's host fills one inbox: Key {{ uint code; uint down; float at; }}");
        }

        return new PreviewBuild(compiled, []);
    }

    public string Show(PreviewBuild build)
    {
        var compiled = (XsCompiled)build.Result;
        _runtime?.Dispose();
        _runtime = new XsRuntime(_device, compiled, Format);
        return $" · xslang: {compiled.Program.Systems.Count} systems, {compiled.Program.Components.Count} components";
    }

    public void Place(Rect2 area)
    {
        _area = area;
        Draw();
    }

    public void UseCamera(Vector4 camera)
    {
        if (camera == _camera)
            return;
        _camera = camera;
        Draw();
    }

    public void UseClock(float seconds, float beats)
    {
        _dt = Math.Clamp(seconds - _time, 0f, 0.1f);
        _time = seconds;
    }

    public void Update(Vector2 pointer, EditorTuning tuning) { }

    public void Reset() => _runtime?.Reset();

    /// <summary>A Key row for every key pressed or let go this frame, stamped with the time the program sees.</summary>
    public void UseKeys(Inputs inputs)
    {
        foreach (ScanCode key in Keys)
        {
            if (inputs.Keyboard.IsPressed(key) || inputs.Keyboard.IsReleased(key))
                _inbox["Key"].Add([(uint)key, inputs.Keyboard.IsPressed(key) ? 1u : 0u, BitConverter.SingleToUInt32Bits(_time)]);
        }
    }

    public void Render(CommandBuffer commands)
    {
        _runtime?.Run(commands, _screen, new XsFrame { Time = _time, Dt = _dt, Size = new Vector2(Width, Height) }, _inbox, Heard);
        _inbox["Key"].Clear();
    }

    /// <summary>What an outbox held, said at most a few times a second: how many rows, the first, and how late it came.</summary>
    private void Heard(XsHeard heard)
    {
        if (_time - _saidAt < 0.25f)
            return;
        _saidAt = _time;
        uint[] row = heard.Rows[0];
        var fields = new List<string>();
        int at = 0;
        foreach (XsField field in heard.Channel.Fields)
        {
            IEnumerable<string> parts = row.Skip(at).Take(field.Words).Select(word => field.Type.StartsWith('f')
                ? BitConverter.UInt32BitsToSingle(word).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                : field.Type.StartsWith('i') ? ((int)word).ToString() : word.ToString());
            fields.Add($"{field.Name}={string.Join(",", parts)}");
            at += field.Words;
        }

        _say($"host heard {heard.Channel.Name} ×{heard.Rows.Length}, first ({string.Join(" ", fields)}): emitted frame {heard.Emitted}, read {heard.Heard - heard.Emitted} frames later");
    }

    /// <summary>The screen fitted into the preview box, following its pan and zoom.</summary>
    private void Draw()
    {
        if (_area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;
        Rect2 rest = PreviewSize.Fit(_area, (int)Width, (int)Height);
        var fitted = new Rect2(rest.Position * _camera.Z + new Vector2(_camera.X, _camera.Y), rest.Size * _camera.Z);
        CanvasServer.Current.Clear(_display);
        CanvasServer.Current.AddTextureRegion(_display, fitted, new Rect2(0f, 0f, 1f, 1f), Colors.White, _shown);
    }

    public void Dispose()
    {
        _runtime?.Dispose();
        CanvasServer.Current.Free(_display);
        _renderer.Textures.Remove(_shown.Id);
        _screen.Dispose();
    }
}
