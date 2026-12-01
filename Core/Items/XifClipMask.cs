namespace Xanadu.Core.Items;

/// <summary>
/// Clips this node's rendered geometry to the silhouette of its parent attachment
/// (or a named attachment via <see cref="MaskAttachmentId"/>): "color inside the lines"
/// for visors, belts, stripes, face features, and emblems.
/// </summary>
public sealed class XifClipMask : XifModule
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Optional attachment id to clip against. When empty, clips against this node's
    /// parent attachment in the <see cref="Xif"/> tree.
    /// </summary>
    public string MaskAttachmentId { get; set; } = "";

    public override XifModule Copy() => new XifClipMask
    {
        Enabled = Enabled,
        MaskAttachmentId = MaskAttachmentId,
    };

    public override bool Same(XifModule other) =>
        other is XifClipMask mask && Enabled == mask.Enabled && MaskAttachmentId == mask.MaskAttachmentId;
}
