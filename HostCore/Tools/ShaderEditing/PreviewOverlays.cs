using System;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What an effect's preview draws over it when asked: its triangles' edges, and lines where uv is 0 and 1 on top of
/// them. Each is its own item running the effect's deform with the overlay in shade's place, so it lands where the effect does.
/// </summary>
internal sealed class PreviewOverlays : IDisposable
{
    /// <summary>One overlay: its item and, while on, its material (the code with the overlay for shade).</summary>
    private sealed class Overlay(MaterialOverlay kind, Handle item)
    {
        public readonly MaterialOverlay Kind = kind;
        public readonly Handle Item = item;
        public bool On;
        public CanvasMaterial? Material;
    }

    private readonly CanvasPipelines _pipelines;
    private readonly string _label;
    private readonly Overlay _triangles, _uv;

    /// <summary>The code overlaid; null while what is shown has no overlays (a graph).</summary>
    private string? _source;

    /// <summary>Made after the effect's item, so they draw over it.</summary>
    public PreviewOverlays(CanvasPipelines pipelines, Handle parent, string label)
    {
        (_pipelines, _label) = (pipelines, label);
        _triangles = new Overlay(MaterialOverlay.Triangles, Item(parent));
        _uv = new Overlay(MaterialOverlay.UvLines, Item(parent));
    }

    private static Handle Item(Handle parent)
    {
        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, parent);
        CanvasServer.Current.SetVisible(item, false);
        return item;
    }

    public Handle Triangles => _triangles.Item;
    public Handle Uv => _uv.Item;

    /// <summary>Compiles the overlays that are on for <paramref name="source"/>, off the frame, so their first draw finds them cached.</summary>
    public void Compile(string source)
    {
        if (_triangles.On)
            SlangShaders.CompileEffectBody(_label, source, SlangShaders.TrianglesOverlay);
        if (_uv.On)
            SlangShaders.CompileEffectBody(_label, source, SlangShaders.UvOverlay);
    }

    public void Turn(bool triangles, bool uv)
    {
        Turn(_triangles, triangles);
        Turn(_uv, uv);
    }

    private void Turn(Overlay overlay, bool on)
    {
        if (overlay.On == on)
            return;
        overlay.On = on;
        Refresh(overlay);
    }

    /// <summary>Overlays <paramref name="source"/> from now on; null for code that has none.</summary>
    public void Use(string? source)
    {
        _source = source;
        Refresh(_triangles);
        Refresh(_uv);
    }

    /// <summary>Gives an overlay a material for the code now shown, or none while it's off.</summary>
    private void Refresh(Overlay overlay)
    {
        CanvasMaterial? previous = overlay.Material;
        overlay.Material = overlay.On && _source is { } source
            ? CanvasMaterial.FromSource(_label, source, overlay: overlay.Kind)
            : null;
        CanvasServer.Current.SetVisible(overlay.Item, overlay.Material is not null);
        if (overlay.Material is not null)
            CanvasServer.Current.SetMaterial(overlay.Item, overlay.Material);
        if (previous is not null)
            _pipelines.Forget(previous);
    }

    /// <summary>The overlays' deform reads the same values as the effect's, so they land where it does.</summary>
    public void Update(EditorTuning tuning, Vector4 camera)
    {
        foreach (Overlay overlay in (ReadOnlySpan<Overlay>)[_triangles, _uv])
            if (overlay.Material is not null)
            {
                tuning.Apply(overlay.Material);
                overlay.Material.Set(PreviewCamera.Uniform, camera);
            }
    }

    public void Dispose()
    {
        foreach (Overlay overlay in (ReadOnlySpan<Overlay>)[_triangles, _uv])
        {
            if (overlay.Material is not null)
                _pipelines.Forget(overlay.Material);
            CanvasServer.Current.Free(overlay.Item);
        }
    }
}
