namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The starter character's colours: hard two-tone cel shading under one light
/// from the upper left, a dark plum line, and a few loud accents.
/// </summary>
internal static class StarterPalette
{
    /// <summary>Outline weight round a part's silhouette, in rig units.</summary>
    public const float Line = 1.7f;

    public static readonly Color InkColour = new("#1b1020");

    public static readonly Color Skin = new("#fbe1d2");
    public static readonly Color SkinShade = new("#e3a593");
    public static readonly Color Blush = new("#f48c8c", 0.55f);
    public static readonly Color Lip = new("#c4576a");

    public static readonly Color Hair = new("#f3f2fb");
    public static readonly Color HairShade = new("#b9b2e2");
    public static readonly Color HairDeep = new("#7d73bd");
    public static readonly Color HairShine = new("#ffffff");

    public static readonly Color Coat = new("#d3182f");
    public static readonly Color CoatShade = new("#8d0b24");
    public static readonly Color CoatLining = new("#3a0b1f");
    public static readonly Color CoatLiningShade = new("#22061a");
    public static readonly Color CoatLight = new("#ff6b6b");

    public static readonly Color Gold = new("#f5c451");
    public static readonly Color GoldShade = new("#b47a1f");

    public static readonly Color Suit = new("#2b2537");
    public static readonly Color SuitShade = new("#17121f");
    public static readonly Color SuitLight = new("#4d4566");

    public static readonly Color Leather = new("#3d2a30");
    public static readonly Color Steel = new("#e2e6f2");
    public static readonly Color SteelShade = new("#8f97b2");

    public static readonly Color Blade = new("#272338");
    public static readonly Color BladeEdge = new("#63f1ff");
    public static readonly Color Glow = new("#d2fdff");

    public static readonly Color Iris = new("#2fd7ff");
    public static readonly Color IrisDeep = new("#0b4f7a");
    public static readonly Color Sclera = new("#ffffff");
}
