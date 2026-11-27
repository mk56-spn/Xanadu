using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Storage;
using Xanadu.Core.Theme;
using Xanadu.Host.Input;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

// Reads the pointer outside UI (BannedSymbols.txt): as the tool shell and the shader tool do, it hands the editor its frame.
#pragma warning disable RS0030

/// <summary>
/// The shader tool's editor (<see cref="ShaderCodeEditor"/> with an <see cref="EffectPreview"/>) in every UI node
/// tagged <see cref="ShaderEditorSlot"/>, for UI that can't build it itself (the docs). Each slot gets the editor's
/// parts as nodes inside it (code over its status bar, the preview over its column on the right) and an editor
/// once it is told what to edit (<see cref="EditShaderStack"/>), fresh from the stack's folder each time. Nothing
/// is saved: Ctrl+S isn't heard. What the editor draws itself hangs under the slot's own canvas item, so it
/// hides, clips and scrolls with the slot; it draws at screen positions, so that item is shifted back by the
/// slot's place. A slot that is hidden is neither updated nor rendered.
/// </summary>
internal sealed class SlottedShaderEditors : IDisposable
{
    private const float Gap = UiMetrics.Space.Md;
    private const float StatusHeight = 32;

    /// <summary>The preview column's width: narrower than the tool's, the code needs the room.</summary>
    private const float SideWidth = 520;

    private sealed class Slot(Entity node, ShaderEditorSlots parts, Handle item)
    {
        public readonly Entity Node = node;
        public readonly ShaderEditorSlots Parts = parts;
        public readonly Handle Item = item;
        public string? Wanted;
        public ShaderCodeEditor? Editor;
    }

    private readonly EntityStore _entities;
    private readonly CanvasRenderer _renderer;
    private readonly HostPointer _pointer;
    private readonly List<Slot> _slots = [];

    public SlottedShaderEditors(EntityStore entities, CanvasRenderer renderer, HostPointer pointer)
    {
        _entities = entities;
        _renderer = renderer;
        _pointer = pointer;
        entities.OnTagsChanged += Heard;
    }

    private void Heard(TagsChanged changed)
    {
        if (changed.AddedTags.Has<ShaderEditorSlot>())
            changed.Entity.AddSignalHandler<EditShaderStack>(signal => Edit(signal.Entity, signal.Event.Path));
    }

    /// <summary>
    /// Puts the stack's files, fresh from disk, in the slot's editor, dropping its edits; the editor is made once,
    /// when the slot is first laid out, and kept, so a switch costs only the compile.
    /// </summary>
    private void Edit(Entity node, string path)
    {
        Slot slot = _slots.Find(s => s.Node == node) ?? Make(node);
        slot.Wanted = path;
        slot.Editor?.Replace(path, ShaderStack.Read(GamePaths.Full(path)));
    }

    private Slot Make(Entity node)
    {
        UiNode row = UiNode.Wrap(node).Row().Cross(StackCrossAlignment.Stretch).Grow();
        UiNode code = row.Column().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Stretch).Grow();
        UiNode codeSlot = code.Column().Grow();
        UiNode bar = code.Column().Height(StatusHeight);
        UiNode divider = row.Column().Width(Gap);
        UiNode side = row.Column().Gap(Gap).Cross(StackCrossAlignment.Stretch).Width(SideWidth);
        UiNode preview = side.Column().Height(MathF.Round(SideWidth * 9f / 16f));
        UiNode under = side.Column().Grow();

        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, node.GetComponent<VisualItem>().Value);
        var slot = new Slot(node, new ShaderEditorSlots(codeSlot, bar, preview, under, divider), item);
        _slots.Add(slot);
        return slot;
    }

    /// <summary>After the UI's systems and layout: builds what is wanted and runs every shown editor.</summary>
    public void Update(float delta, float time, MoonWorks.Input.Inputs inputs)
    {
        var frame = new ToolFrame(delta, time, _pointer.Position, _pointer.LeftDown, inputs);
        foreach (Slot slot in _slots)
        {
            if (!slot.Node.Enabled)
                continue;

            CanvasServer.Current.SetTransform(slot.Item,
                new Transform2D(0, -UiTransform.WorldPosition(slot.Node, slot.Node.GetComponent<Core.Position>().Value)));
            if (slot.Editor is null && slot.Wanted is { } path && UiLayout.Settled(slot.Parts.Code.Entity) && UiLayout.Settled(slot.Parts.Side.Entity))
                slot.Editor = Open(slot, path);
            slot.Editor?.Update(frame);
        }
    }

    private ShaderCodeEditor Open(Slot slot, string path) =>
        new(_entities, slot.Item, slot.Parts, path, ShaderStack.Read(GamePaths.Full(path)),
            item => new EffectPreview(_renderer, item, path));

    /// <summary>The shown editors' own GPU passes, before the canvas draws.</summary>
    public void Render(MoonWorks.Graphics.CommandBuffer commands)
    {
        foreach (Slot slot in _slots)
        {
            if (slot.Node.Enabled)
                slot.Editor?.Render(commands);
        }
    }

    public void Dispose()
    {
        _entities.OnTagsChanged -= Heard;
        foreach (Slot slot in _slots)
            slot.Editor?.Dispose();
    }
}
