using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What INSPECT (<c>ide.inspect</c>) and RESOURCES (<c>ide.resources</c>) show, as the rows their trees take: each list
/// numbered, sent again each frame until the world says it took that number. Back from INSPECT comes the newest field
/// edit (<c>ideFieldEdit</c>), which the host carries out with its <see cref="IdeRequest.SetField"/>.
/// </summary>
internal sealed class IdePanelRows
{
    private static readonly InboxId<IdeFileRow> InspectRowsInbox = new("ideInspectRows");
    private static readonly InboxId<IdeRowAct> InspectActsInbox = new("ideInspectActs");
    private static readonly InboxId<Vector4> InspectNumsInbox = new("ideInspectNums");
    private static readonly InboxId<IdeDockRow> InspectAtInbox = new("ideInspectAt");
    private static readonly InboxId<IdeDockRow> InspectTitleInbox = new("ideInspectTitle");
    private static readonly InboxId<IdeFileRow> KindsInbox = new("ideKinds");
    private static readonly InboxId<IdeFileRow> ResourceRowsInbox = new("ideResourceRows");
    private static readonly InboxId<IdeRowAct> ResourceActsInbox = new("ideResourceActs");
    private static readonly InboxId<IdeDockRow> ResourceAtInbox = new("ideResourceAt");
    private static readonly InboxId<IdeDockRow> ResourceTitleInbox = new("ideResourceTitle");
    private static readonly OutboxId<uint> InspectAckOutbox = new("ideInspectAck");
    private static readonly OutboxId<uint> ResourcesAckOutbox = new("ideResourcesAck");
    private static readonly OutboxId<uint> FieldEditOutbox = new("ideFieldEdit");

    /// <summary>A list of rows, what each does and their numbers.</summary>
    public sealed record Rows(IdeFileRow[] Items, IdeRowAct[] Acts, Vector4[] Numbers)
    {
        public static readonly Rows Empty = new([], [], []);

        public static Rows Of(IdeRowsBuilder b) => new(b.Rows, b.Acts, b.Numbers);

        public bool Same(Rows other) => IdeRowsBuilder.Same(Items, other.Items) && IdeRowsBuilder.Same(Acts, other.Acts)
            && IdeRowsBuilder.Same(Numbers, other.Numbers);
    }

    private Rows _inspect = Rows.Empty, _resources = Rows.Empty;
    private IdeFileRow[] _kinds = [];
    private IdeFileRow.Name48 _inspectTitle, _resourceTitle;
    private uint _inspectNumber, _kindsNumber, _resourcesNumber, _flags, _thing;
    private uint _inspectAck, _kindsAck, _resourcesAck;

    /// <summary>The newest field edit: its ask's number, the field's number, how many numbers, whether it is finished (a drag sends many before), and the numbers.</summary>
    public (uint Request, uint Field, int Count, bool Done, Vector4 Value) FieldEdit { get; private set; }

    /// <summary>FIND's row and HISTORY's list (<c>ide.find</c>).</summary>
    public IdeFindLink Find { get; } = new();

    /// <summary>INSPECT's rows, head words, flags (<c>IdeInspect*</c>) and the pass or resource shown's number + 1.</summary>
    public void ShowInspect(Rows rows, string title, uint flags, uint thing)
    {
        if (!rows.Same(_inspect))
            (_inspect, _inspectNumber) = (rows, _inspectNumber + 1);
        (_inspectTitle, _flags, _thing) = (Title(title), flags, thing);
    }

    /// <summary>The components and tags the picker offers.</summary>
    public void ShowKinds(IdeFileRow[] kinds)
    {
        if (!IdeRowsBuilder.Same(kinds, _kinds))
            (_kinds, _kindsNumber) = (kinds, _kindsNumber + 1);
    }

    public void ShowResources(Rows rows, string title)
    {
        if (!rows.Same(_resources))
            (_resources, _resourcesNumber) = (rows, _resourcesNumber + 1);
        _resourceTitle = Title(title);
    }

    /// <summary>The world was made again: everything is sent anew.</summary>
    public void Restart()
    {
        (_inspectAck, _kindsAck, _resourcesAck, FieldEdit) = (0, 0, 0, default);
        Find.Lines.Restart();
    }

    public void Read(IGpuBridge bridge)
    {
        Find.Read(bridge);
        if (bridge.ReadOutbox(InspectAckOutbox) is { Length: >= 2 } inspect)
            (_inspectAck, _kindsAck) = (inspect[0], inspect[1]);
        if (bridge.ReadOutbox(ResourcesAckOutbox) is { Length: >= 1 } resources)
            _resourcesAck = resources[0];
        if (bridge.ReadOutbox(FieldEditOutbox) is { Length: >= 8 } edit && edit[0] != FieldEdit.Request)
            FieldEdit = (edit[0], edit[1], (int)Math.Clamp(edit[2], 1u, 4u), edit[3] != 0, new Vector4(
                BitConverter.UInt32BitsToSingle(edit[4]), BitConverter.UInt32BitsToSingle(edit[5]),
                BitConverter.UInt32BitsToSingle(edit[6]), BitConverter.UInt32BitsToSingle(edit[7])));
    }

    public void Send(IGpuBridge bridge)
    {
        Find.Send(bridge);
        Span<IdeDockRow> at = bridge.WriteInbox(InspectAtInbox, 2);
        at[0] = new IdeDockRow(_inspectNumber, (uint)_inspect.Items.Length, _flags, _thing);
        at[1] = new IdeDockRow(_kindsNumber, (uint)_kinds.Length, 0, 0);
        Words(bridge.WriteInbox(InspectTitleInbox, 3), _inspectTitle);
        if (_inspectAck != _inspectNumber + 1)
        {
            _inspect.Items.CopyTo(bridge.WriteInbox(InspectRowsInbox, _inspect.Items.Length));
            _inspect.Acts.CopyTo(bridge.WriteInbox(InspectActsInbox, _inspect.Acts.Length));
            _inspect.Numbers.CopyTo(bridge.WriteInbox(InspectNumsInbox, _inspect.Numbers.Length));
        }
        if (_kindsAck != _kindsNumber + 1)
            _kinds.CopyTo(bridge.WriteInbox(KindsInbox, _kinds.Length));
        bridge.WriteInbox(ResourceAtInbox, 1)[0] = new IdeDockRow(_resourcesNumber, (uint)_resources.Items.Length, 0, 0);
        Words(bridge.WriteInbox(ResourceTitleInbox, 3), _resourceTitle);
        if (_resourcesAck != _resourcesNumber + 1)
        {
            _resources.Items.CopyTo(bridge.WriteInbox(ResourceRowsInbox, _resources.Items.Length));
            _resources.Acts.CopyTo(bridge.WriteInbox(ResourceActsInbox, _resources.Acts.Length));
        }
    }

    private static IdeFileRow.Name48 Title(string text) => IdeFileRow.Name48.Of(IdeRowsBuilder.Plain(text));

    /// <summary>Forty-eight characters as three <c>uint4</c>s.</summary>
    private static void Words(Span<IdeDockRow> rows, IdeFileRow.Name48 words)
    {
        Span<uint> into = MemoryMarshal.Cast<IdeDockRow, uint>(rows);
        for (int i = 0; i < 12; i++)
            into[i] = words[i];
    }
}
