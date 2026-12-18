module engine.font.bidi;

// A simplified Unicode bidirectional algorithm (UAX #9) for one thread, a pure function library over a run held in
// a fixed local array (BidiMost = 128 code points).
//
//     BidiRun r = bidiStart();
//     bidiPush(r, cp) for each code point;          // the logical run, one paragraph
//     bidiResolve(r, BidiAuto);                     // r.para, r.level[i]
//     bidiLine(r, 0u, r.count);                     // r.order[v] = logical index shown at visual place v
//
// bidiLine takes the line to reorder, so a wrapped paragraph calls it once per line over its own [from, to).
//
// Covered: Bidi_Class by ranges (L R AL EN ES ET AN CS NSM BN B S WS ON LRI RLI FSI PDI; Unicode 17 data, and the
// block defaults for unassigned code points), P2/P3 paragraph level (isolates skipped), the isolates LRI RLI FSI PDI
// with their matching (X5a-X6a, X10 isolating run sequences with sos and eos), W1-W7, N1, N2, I1, I2, L1 (separators
// and trailing white space and isolate marks back to the paragraph level) and L2 (reorder per line).
// Skipped: the explicit embeddings and overrides LRE RLE LRO RLO PDF (read as BN, so they do nothing); N0 (paired
// brackets keep the direction of the text around them); L3 and L4 (combining marks and mirroring: a renderer mirrors
// a glyph in an odd level itself); and paragraph splitting (a B in the run just ends its line's white space).
// BN (zero-width marks) takes the level of the code point before it and is left out of every rule. A run past 128
// code points is cut at 128.

public const uint BdL = 1u;
public const uint BdR = 2u;
public const uint BdAL = 3u;
public const uint BdEN = 4u;
public const uint BdES = 5u;
public const uint BdET = 6u;
public const uint BdAN = 7u;
public const uint BdCS = 8u;
public const uint BdNSM = 9u;
public const uint BdBN = 10u;
public const uint BdB = 11u;
public const uint BdS = 12u;
public const uint BdWS = 13u;
public const uint BdON = 14u;
public const uint BdLRI = 15u;
public const uint BdRLI = 16u;
public const uint BdFSI = 17u;
public const uint BdPDI = 18u;

public const uint BidiMost = 128u;
/// The paragraph level to pass to bidiResolve to find it from the text (P2, P3); 0 and 1 force left and right.
public const uint BidiAuto = 2u;

/// A run's code points' classes, resolved levels and, after bidiLine, visual order.
public struct BidiRun {
    uint cls[128];     // the Bidi_Class of each code point, as bidiPush puts it
    uint level[128];   // the resolved embedding level of each code point
    uint pair[128];    // an isolate initiator's matching PDI, a matched PDI's initiator, else the count
    uint seq[128];     // the code points of the isolating run sequence being resolved
    uint type[128];    // their classes while the weak and neutral rules change them; bidiLine's scratch levels
    uint order[128];   // after bidiLine: the logical index shown at each visual place; scratch before
    uint count;
    uint para;         // the paragraph level
}

public BidiRun bidiStart()
{
    BidiRun r;
    r.count = 0u;
    r.para = 0u;
    return r;
}

// Sorted (start | class << 21) runs; a run lasts to the next entry.
static const uint BidiRuns[1263] = {
    0x01400000u, 0x01800009u, 0x0160000Au, 0x0180000Bu, 0x01A0000Cu, 0x0160000Du, 0x0140000Eu, 0x0160001Cu,
    0x0180001Fu, 0x01A00020u, 0x01C00021u, 0x00C00023u, 0x01C00026u, 0x00A0002Bu, 0x0100002Cu, 0x00A0002Du,
    0x0100002Eu, 0x00800030u, 0x0100003Au, 0x01C0003Bu, 0x00200041u, 0x01C0005Bu, 0x00200061u, 0x01C0007Bu,
    0x0140007Fu, 0x01600085u, 0x01400086u, 0x010000A0u, 0x01C000A1u, 0x00C000A2u, 0x01C000A6u, 0x002000AAu,
    0x01C000ABu, 0x014000ADu, 0x01C000AEu, 0x00C000B0u, 0x008000B2u, 0x01C000B4u, 0x002000B5u, 0x01C000B6u,
    0x008000B9u, 0x002000BAu, 0x01C000BBu, 0x002000C0u, 0x01C000D7u, 0x002000D8u, 0x01C000F7u, 0x002000F8u,
    0x01C002B9u, 0x002002BBu, 0x01C002C2u, 0x002002D0u, 0x01C002D2u, 0x002002E0u, 0x01C002E5u, 0x002002EEu,
    0x01C002EFu, 0x01200300u, 0x00200370u, 0x01C00374u, 0x00200376u, 0x01C0037Eu, 0x0020037Fu, 0x01C00384u,
    0x00200386u, 0x01C00387u, 0x00200388u, 0x01C003F6u, 0x002003F7u, 0x01200483u, 0x0020048Au, 0x01C0058Au,
    0x0020058Bu, 0x01C0058Du, 0x00C0058Fu, 0x00400590u, 0x01200591u, 0x004005BEu, 0x012005BFu, 0x004005C0u,
    0x012005C1u, 0x004005C3u, 0x012005C4u, 0x004005C6u, 0x012005C7u, 0x004005C8u, 0x00E00600u, 0x01C00606u,
    0x00600608u, 0x00C00609u, 0x0060060Bu, 0x0100060Cu, 0x0060060Du, 0x01C0060Eu, 0x01200610u, 0x0060061Bu,
    0x0120064Bu, 0x00E00660u, 0x00C0066Au, 0x00E0066Bu, 0x0060066Du, 0x01200670u, 0x00600671u, 0x012006D6u,
    0x00E006DDu, 0x01C006DEu, 0x012006DFu, 0x006006E5u, 0x012006E7u, 0x01C006E9u, 0x012006EAu, 0x006006EEu,
    0x008006F0u, 0x006006FAu, 0x01200711u, 0x00600712u, 0x01200730u, 0x0060074Bu, 0x012007A6u, 0x006007B1u,
    0x004007C0u, 0x012007EBu, 0x004007F4u, 0x01C007F6u, 0x004007FAu, 0x012007FDu, 0x004007FEu, 0x01200816u,
    0x0040081Au, 0x0120081Bu, 0x00400824u, 0x01200825u, 0x00400828u, 0x01200829u, 0x0040082Eu, 0x01200859u,
    0x0040085Cu, 0x00600860u, 0x00E00890u, 0x00600892u, 0x01200897u, 0x006008A0u, 0x012008CAu, 0x00E008E2u,
    0x012008E3u, 0x00200903u, 0x0120093Au, 0x0020093Bu, 0x0120093Cu, 0x0020093Du, 0x01200941u, 0x00200949u,
    0x0120094Du, 0x0020094Eu, 0x01200951u, 0x00200958u, 0x01200962u, 0x00200964u, 0x01200981u, 0x00200982u,
    0x012009BCu, 0x002009BDu, 0x012009C1u, 0x002009C5u, 0x012009CDu, 0x002009CEu, 0x012009E2u, 0x002009E4u,
    0x00C009F2u, 0x002009F4u, 0x00C009FBu, 0x002009FCu, 0x012009FEu, 0x002009FFu, 0x01200A01u, 0x00200A03u,
    0x01200A3Cu, 0x00200A3Du, 0x01200A41u, 0x00200A43u, 0x01200A47u, 0x00200A49u, 0x01200A4Bu, 0x00200A4Eu,
    0x01200A51u, 0x00200A52u, 0x01200A70u, 0x00200A72u, 0x01200A75u, 0x00200A76u, 0x01200A81u, 0x00200A83u,
    0x01200ABCu, 0x00200ABDu, 0x01200AC1u, 0x00200AC6u, 0x01200AC7u, 0x00200AC9u, 0x01200ACDu, 0x00200ACEu,
    0x01200AE2u, 0x00200AE4u, 0x00C00AF1u, 0x00200AF2u, 0x01200AFAu, 0x00200B00u, 0x01200B01u, 0x00200B02u,
    0x01200B3Cu, 0x00200B3Du, 0x01200B3Fu, 0x00200B40u, 0x01200B41u, 0x00200B45u, 0x01200B4Du, 0x00200B4Eu,
    0x01200B55u, 0x00200B57u, 0x01200B62u, 0x00200B64u, 0x01200B82u, 0x00200B83u, 0x01200BC0u, 0x00200BC1u,
    0x01200BCDu, 0x00200BCEu, 0x01C00BF3u, 0x00C00BF9u, 0x01C00BFAu, 0x00200BFBu, 0x01200C00u, 0x00200C01u,
    0x01200C04u, 0x00200C05u, 0x01200C3Cu, 0x00200C3Du, 0x01200C3Eu, 0x00200C41u, 0x01200C46u, 0x00200C49u,
    0x01200C4Au, 0x00200C4Eu, 0x01200C55u, 0x00200C57u, 0x01200C62u, 0x00200C64u, 0x01C00C78u, 0x00200C7Fu,
    0x01200C81u, 0x00200C82u, 0x01200CBCu, 0x00200CBDu, 0x01200CCCu, 0x00200CCEu, 0x01200CE2u, 0x00200CE4u,
    0x01200D00u, 0x00200D02u, 0x01200D3Bu, 0x00200D3Du, 0x01200D41u, 0x00200D45u, 0x01200D4Du, 0x00200D4Eu,
    0x01200D62u, 0x00200D64u, 0x01200D81u, 0x00200D82u, 0x01200DCAu, 0x00200DCBu, 0x01200DD2u, 0x00200DD5u,
    0x01200DD6u, 0x00200DD7u, 0x01200E31u, 0x00200E32u, 0x01200E34u, 0x00200E3Bu, 0x00C00E3Fu, 0x00200E40u,
    0x01200E47u, 0x00200E4Fu, 0x01200EB1u, 0x00200EB2u, 0x01200EB4u, 0x00200EBDu, 0x01200EC8u, 0x00200ECFu,
    0x01200F18u, 0x00200F1Au, 0x01200F35u, 0x00200F36u, 0x01200F37u, 0x00200F38u, 0x01200F39u, 0x01C00F3Au,
    0x00200F3Eu, 0x01200F71u, 0x00200F7Fu, 0x01200F80u, 0x00200F85u, 0x01200F86u, 0x00200F88u, 0x01200F8Du,
    0x00200F98u, 0x01200F99u, 0x00200FBDu, 0x01200FC6u, 0x00200FC7u, 0x0120102Du, 0x00201031u, 0x01201032u,
    0x00201038u, 0x01201039u, 0x0020103Bu, 0x0120103Du, 0x0020103Fu, 0x01201058u, 0x0020105Au, 0x0120105Eu,
    0x00201061u, 0x01201071u, 0x00201075u, 0x01201082u, 0x00201083u, 0x01201085u, 0x00201087u, 0x0120108Du,
    0x0020108Eu, 0x0120109Du, 0x0020109Eu, 0x0120135Du, 0x00201360u, 0x01C01390u, 0x0020139Au, 0x01C01400u,
    0x00201401u, 0x01A01680u, 0x00201681u, 0x01C0169Bu, 0x0020169Du, 0x01201712u, 0x00201715u, 0x01201732u,
    0x00201734u, 0x01201752u, 0x00201754u, 0x01201772u, 0x00201774u, 0x012017B4u, 0x002017B6u, 0x012017B7u,
    0x002017BEu, 0x012017C6u, 0x002017C7u, 0x012017C9u, 0x002017D4u, 0x00C017DBu, 0x002017DCu, 0x012017DDu,
    0x002017DEu, 0x01C017F0u, 0x002017FAu, 0x01C01800u, 0x0120180Bu, 0x0140180Eu, 0x0120180Fu, 0x00201810u,
    0x01201885u, 0x00201887u, 0x012018A9u, 0x002018AAu, 0x01201920u, 0x00201923u, 0x01201927u, 0x00201929u,
    0x01201932u, 0x00201933u, 0x01201939u, 0x0020193Cu, 0x01C01940u, 0x00201941u, 0x01C01944u, 0x00201946u,
    0x01C019DEu, 0x00201A00u, 0x01201A17u, 0x00201A19u, 0x01201A1Bu, 0x00201A1Cu, 0x01201A56u, 0x00201A57u,
    0x01201A58u, 0x00201A5Fu, 0x01201A60u, 0x00201A61u, 0x01201A62u, 0x00201A63u, 0x01201A65u, 0x00201A6Du,
    0x01201A73u, 0x00201A7Du, 0x01201A7Fu, 0x00201A80u, 0x01201AB0u, 0x00201ADEu, 0x01201AE0u, 0x00201AECu,
    0x01201B00u, 0x00201B04u, 0x01201B34u, 0x00201B35u, 0x01201B36u, 0x00201B3Bu, 0x01201B3Cu, 0x00201B3Du,
    0x01201B42u, 0x00201B43u, 0x01201B6Bu, 0x00201B74u, 0x01201B80u, 0x00201B82u, 0x01201BA2u, 0x00201BA6u,
    0x01201BA8u, 0x00201BAAu, 0x01201BABu, 0x00201BAEu, 0x01201BE6u, 0x00201BE7u, 0x01201BE8u, 0x00201BEAu,
    0x01201BEDu, 0x00201BEEu, 0x01201BEFu, 0x00201BF2u, 0x01201C2Cu, 0x00201C34u, 0x01201C36u, 0x00201C38u,
    0x01201CD0u, 0x00201CD3u, 0x01201CD4u, 0x00201CE1u, 0x01201CE2u, 0x00201CE9u, 0x01201CEDu, 0x00201CEEu,
    0x01201CF4u, 0x00201CF5u, 0x01201CF8u, 0x00201CFAu, 0x01201DC0u, 0x00201E00u, 0x01C01FBDu, 0x00201FBEu,
    0x01C01FBFu, 0x00201FC2u, 0x01C01FCDu, 0x00201FD0u, 0x01C01FDDu, 0x00201FE0u, 0x01C01FEDu, 0x00201FF0u,
    0x01C01FFDu, 0x00201FFFu, 0x01A02000u, 0x0140200Bu, 0x0020200Eu, 0x0040200Fu, 0x01C02010u, 0x01A02028u,
    0x01602029u, 0x0140202Au, 0x0100202Fu, 0x00C02030u, 0x01C02035u, 0x01002044u, 0x01C02045u, 0x01A0205Fu,
    0x01402060u, 0x01E02066u, 0x02002067u, 0x02202068u, 0x02402069u, 0x0140206Au, 0x00802070u, 0x00202071u,
    0x00802074u, 0x00A0207Au, 0x01C0207Cu, 0x0020207Fu, 0x00802080u, 0x00A0208Au, 0x01C0208Cu, 0x0020208Fu,
    0x00C020A0u, 0x012020D0u, 0x002020F1u, 0x01C02100u, 0x00202102u, 0x01C02103u, 0x00202107u, 0x01C02108u,
    0x0020210Au, 0x01C02114u, 0x00202115u, 0x01C02116u, 0x00202119u, 0x01C0211Eu, 0x00202124u, 0x01C02125u,
    0x00202126u, 0x01C02127u, 0x00202128u, 0x01C02129u, 0x0020212Au, 0x00C0212Eu, 0x0020212Fu, 0x01C0213Au,
    0x0020213Cu, 0x01C02140u, 0x00202145u, 0x01C0214Au, 0x0020214Eu, 0x01C02150u, 0x00202160u, 0x01C02189u,
    0x0020218Cu, 0x01C02190u, 0x00A02212u, 0x00C02213u, 0x01C02214u, 0x00202336u, 0x01C0237Bu, 0x00202395u,
    0x01C02396u, 0x0020242Au, 0x01C02440u, 0x0020244Bu, 0x01C02460u, 0x00802488u, 0x0020249Cu, 0x01C024EAu,
    0x002026ACu, 0x01C026ADu, 0x00202800u, 0x01C02900u, 0x00202B74u, 0x01C02B76u, 0x00202C00u, 0x01C02CE5u,
    0x00202CEBu, 0x01202CEFu, 0x00202CF2u, 0x01C02CF9u, 0x00202D00u, 0x01202D7Fu, 0x00202D80u, 0x01202DE0u,
    0x01C02E00u, 0x00202E5Eu, 0x01C02E80u, 0x00202E9Au, 0x01C02E9Bu, 0x00202EF4u, 0x01C02F00u, 0x00202FD6u,
    0x01C02FF0u, 0x01A03000u, 0x01C03001u, 0x00203005u, 0x01C03008u, 0x00203021u, 0x0120302Au, 0x0020302Eu,
    0x01C03030u, 0x00203031u, 0x01C03036u, 0x00203038u, 0x01C0303Du, 0x00203040u, 0x01203099u, 0x01C0309Bu,
    0x0020309Du, 0x01C030A0u, 0x002030A1u, 0x01C030FBu, 0x002030FCu, 0x01C031C0u, 0x002031E6u, 0x01C031EFu,
    0x002031F0u, 0x01C0321Du, 0x0020321Fu, 0x01C03250u, 0x00203260u, 0x01C0327Cu, 0x0020327Fu, 0x01C032B1u,
    0x002032C0u, 0x01C032CCu, 0x002032D0u, 0x01C03377u, 0x0020337Bu, 0x01C033DEu, 0x002033E0u, 0x01C033FFu,
    0x00203400u, 0x01C04DC0u, 0x00204E00u, 0x01C0A490u, 0x0020A4C7u, 0x01C0A60Du, 0x0020A610u, 0x0120A66Fu,
    0x01C0A673u, 0x0120A674u, 0x01C0A67Eu, 0x0020A680u, 0x0120A69Eu, 0x0020A6A0u, 0x0120A6F0u, 0x0020A6F2u,
    0x01C0A700u, 0x0020A722u, 0x01C0A788u, 0x0020A789u, 0x0120A802u, 0x0020A803u, 0x0120A806u, 0x0020A807u,
    0x0120A80Bu, 0x0020A80Cu, 0x0120A825u, 0x0020A827u, 0x01C0A828u, 0x0120A82Cu, 0x0020A82Du, 0x00C0A838u,
    0x0020A83Au, 0x01C0A874u, 0x0020A878u, 0x0120A8C4u, 0x0020A8C6u, 0x0120A8E0u, 0x0020A8F2u, 0x0120A8FFu,
    0x0020A900u, 0x0120A926u, 0x0020A92Eu, 0x0120A947u, 0x0020A952u, 0x0120A980u, 0x0020A983u, 0x0120A9B3u,
    0x0020A9B4u, 0x0120A9B6u, 0x0020A9BAu, 0x0120A9BCu, 0x0020A9BEu, 0x0120A9E5u, 0x0020A9E6u, 0x0120AA29u,
    0x0020AA2Fu, 0x0120AA31u, 0x0020AA33u, 0x0120AA35u, 0x0020AA37u, 0x0120AA43u, 0x0020AA44u, 0x0120AA4Cu,
    0x0020AA4Du, 0x0120AA7Cu, 0x0020AA7Du, 0x0120AAB0u, 0x0020AAB1u, 0x0120AAB2u, 0x0020AAB5u, 0x0120AAB7u,
    0x0020AAB9u, 0x0120AABEu, 0x0020AAC0u, 0x0120AAC1u, 0x0020AAC2u, 0x0120AAECu, 0x0020AAEEu, 0x0120AAF6u,
    0x0020AAF7u, 0x01C0AB6Au, 0x0020AB6Cu, 0x0120ABE5u, 0x0020ABE6u, 0x0120ABE8u, 0x0020ABE9u, 0x0120ABEDu,
    0x0020ABEEu, 0x0040FB1Du, 0x0120FB1Eu, 0x0040FB1Fu, 0x00A0FB29u, 0x0040FB2Au, 0x0060FB50u, 0x01C0FBC3u,
    0x0060FBD3u, 0x01C0FD3Eu, 0x0060FD50u, 0x01C0FD90u, 0x0060FD92u, 0x01C0FDC8u, 0x0140FDD0u, 0x0060FDF0u,
    0x01C0FDFDu, 0x0120FE00u, 0x01C0FE10u, 0x0020FE1Au, 0x0120FE20u, 0x01C0FE30u, 0x0100FE50u, 0x01C0FE51u,
    0x0100FE52u, 0x0020FE53u, 0x01C0FE54u, 0x0100FE55u, 0x01C0FE56u, 0x00C0FE5Fu, 0x01C0FE60u, 0x00A0FE62u,
    0x01C0FE64u, 0x0020FE67u, 0x01C0FE68u, 0x00C0FE69u, 0x01C0FE6Bu, 0x0020FE6Cu, 0x0060FE70u, 0x0140FEFFu,
    0x0020FF00u, 0x01C0FF01u, 0x00C0FF03u, 0x01C0FF06u, 0x00A0FF0Bu, 0x0100FF0Cu, 0x00A0FF0Du, 0x0100FF0Eu,
    0x0080FF10u, 0x0100FF1Au, 0x01C0FF1Bu, 0x0020FF21u, 0x01C0FF3Bu, 0x0020FF41u, 0x01C0FF5Bu, 0x0020FF66u,
    0x00C0FFE0u, 0x01C0FFE2u, 0x00C0FFE5u, 0x0020FFE7u, 0x01C0FFE8u, 0x0020FFEFu, 0x0140FFF0u, 0x01C0FFF9u,
    0x0140FFFEu, 0x00210000u, 0x01C10101u, 0x00210102u, 0x01C10140u, 0x0021018Du, 0x01C10190u, 0x0021019Du,
    0x01C101A0u, 0x002101A1u, 0x012101FDu, 0x002101FEu, 0x012102E0u, 0x008102E1u, 0x002102FCu, 0x01210376u,
    0x0021037Bu, 0x00410800u, 0x01C1091Fu, 0x00410920u, 0x01210A01u, 0x00410A04u, 0x01210A05u, 0x00410A07u,
    0x01210A0Cu, 0x00410A10u, 0x01210A38u, 0x00410A3Bu, 0x01210A3Fu, 0x00410A40u, 0x01210AE5u, 0x00410AE7u,
    0x01C10B39u, 0x00410B40u, 0x00610D00u, 0x01210D24u, 0x00610D28u, 0x00E10D30u, 0x00610D3Au, 0x00E10D40u,
    0x00410D4Au, 0x01210D69u, 0x01C10D6Eu, 0x00410D6Fu, 0x00E10E60u, 0x00410E7Fu, 0x01210EABu, 0x00410EADu,
    0x00610EC0u, 0x01C10ED0u, 0x00610ED9u, 0x01210EFAu, 0x00410F00u, 0x00610F30u, 0x01210F46u, 0x00610F51u,
    0x00410F70u, 0x01210F82u, 0x00410F86u, 0x00211000u, 0x01211001u, 0x00211002u, 0x01211038u, 0x00211047u,
    0x01C11052u, 0x00211066u, 0x01211070u, 0x00211071u, 0x01211073u, 0x00211075u, 0x0121107Fu, 0x00211082u,
    0x012110B3u, 0x002110B7u, 0x012110B9u, 0x002110BBu, 0x012110C2u, 0x002110C3u, 0x01211100u, 0x00211103u,
    0x01211127u, 0x0021112Cu, 0x0121112Du, 0x00211135u, 0x01211173u, 0x00211174u, 0x01211180u, 0x00211182u,
    0x012111B6u, 0x002111BFu, 0x012111C9u, 0x002111CDu, 0x012111CFu, 0x002111D0u, 0x0121122Fu, 0x00211232u,
    0x01211234u, 0x00211235u, 0x01211236u, 0x00211238u, 0x0121123Eu, 0x0021123Fu, 0x01211241u, 0x00211242u,
    0x012112DFu, 0x002112E0u, 0x012112E3u, 0x002112EBu, 0x01211300u, 0x00211302u, 0x0121133Bu, 0x0021133Du,
    0x01211340u, 0x00211341u, 0x01211366u, 0x0021136Du, 0x01211370u, 0x00211375u, 0x012113BBu, 0x002113C1u,
    0x012113CEu, 0x002113CFu, 0x012113D0u, 0x002113D1u, 0x012113D2u, 0x002113D3u, 0x012113E1u, 0x002113E3u,
    0x01211438u, 0x00211440u, 0x01211442u, 0x00211445u, 0x01211446u, 0x00211447u, 0x0121145Eu, 0x0021145Fu,
    0x012114B3u, 0x002114B9u, 0x012114BAu, 0x002114BBu, 0x012114BFu, 0x002114C1u, 0x012114C2u, 0x002114C4u,
    0x012115B2u, 0x002115B6u, 0x012115BCu, 0x002115BEu, 0x012115BFu, 0x002115C1u, 0x012115DCu, 0x002115DEu,
    0x01211633u, 0x0021163Bu, 0x0121163Du, 0x0021163Eu, 0x0121163Fu, 0x00211641u, 0x01C11660u, 0x0021166Du,
    0x012116ABu, 0x002116ACu, 0x012116ADu, 0x002116AEu, 0x012116B0u, 0x002116B6u, 0x012116B7u, 0x002116B8u,
    0x0121171Du, 0x0021171Eu, 0x0121171Fu, 0x00211720u, 0x01211722u, 0x00211726u, 0x01211727u, 0x0021172Cu,
    0x0121182Fu, 0x00211838u, 0x01211839u, 0x0021183Bu, 0x0121193Bu, 0x0021193Du, 0x0121193Eu, 0x0021193Fu,
    0x01211943u, 0x00211944u, 0x012119D4u, 0x002119D8u, 0x012119DAu, 0x002119DCu, 0x012119E0u, 0x002119E1u,
    0x01211A01u, 0x00211A07u, 0x01211A09u, 0x00211A0Bu, 0x01211A33u, 0x00211A39u, 0x01211A3Bu, 0x00211A3Fu,
    0x01211A47u, 0x00211A48u, 0x01211A51u, 0x00211A57u, 0x01211A59u, 0x00211A5Cu, 0x01211A8Au, 0x00211A97u,
    0x01211A98u, 0x00211A9Au, 0x01211B60u, 0x00211B61u, 0x01211B62u, 0x00211B65u, 0x01211B66u, 0x00211B67u,
    0x01211C30u, 0x00211C37u, 0x01211C38u, 0x00211C3Eu, 0x01211C92u, 0x00211CA8u, 0x01211CAAu, 0x00211CB1u,
    0x01211CB2u, 0x00211CB4u, 0x01211CB5u, 0x00211CB7u, 0x01211D31u, 0x00211D37u, 0x01211D3Au, 0x00211D3Bu,
    0x01211D3Cu, 0x00211D3Eu, 0x01211D3Fu, 0x00211D46u, 0x01211D47u, 0x00211D48u, 0x01211D90u, 0x00211D92u,
    0x01211D95u, 0x00211D96u, 0x01211D97u, 0x00211D98u, 0x01211EF3u, 0x00211EF5u, 0x01211F00u, 0x00211F02u,
    0x01211F36u, 0x00211F3Bu, 0x01211F40u, 0x00211F41u, 0x01211F42u, 0x00211F43u, 0x01211F5Au, 0x00211F5Bu,
    0x01C11FD5u, 0x00C11FDDu, 0x01C11FE1u, 0x00211FF2u, 0x01213440u, 0x00213441u, 0x01213447u, 0x00213456u,
    0x0121611Eu, 0x0021612Au, 0x0121612Du, 0x00216130u, 0x01216AF0u, 0x00216AF5u, 0x01216B30u, 0x00216B37u,
    0x01216F4Fu, 0x00216F50u, 0x01216F8Fu, 0x00216F93u, 0x01C16FE2u, 0x00216FE3u, 0x01216FE4u, 0x00216FE5u,
    0x0121BC9Du, 0x0021BC9Fu, 0x0141BCA0u, 0x0021BCA4u, 0x01C1CC00u, 0x0021CCD6u, 0x0081CCF0u, 0x01C1CCFAu,
    0x0021CCFDu, 0x01C1CD00u, 0x0021CEB4u, 0x01C1CEBAu, 0x0021CED1u, 0x01C1CEE0u, 0x0021CEF1u, 0x0121CF00u,
    0x0021CF2Eu, 0x0121CF30u, 0x0021CF47u, 0x0121D167u, 0x0021D16Au, 0x0141D173u, 0x0121D17Bu, 0x0021D183u,
    0x0121D185u, 0x0021D18Cu, 0x0121D1AAu, 0x0021D1AEu, 0x01C1D1E9u, 0x0021D1EBu, 0x01C1D200u, 0x0121D242u,
    0x01C1D245u, 0x0021D246u, 0x01C1D300u, 0x0021D357u, 0x01C1D6C1u, 0x0021D6C2u, 0x01C1D6DBu, 0x0021D6DCu,
    0x01C1D6FBu, 0x0021D6FCu, 0x01C1D715u, 0x0021D716u, 0x01C1D735u, 0x0021D736u, 0x01C1D74Fu, 0x0021D750u,
    0x01C1D76Fu, 0x0021D770u, 0x01C1D789u, 0x0021D78Au, 0x01C1D7A9u, 0x0021D7AAu, 0x01C1D7C3u, 0x0021D7C4u,
    0x0081D7CEu, 0x0021D800u, 0x0121DA00u, 0x0021DA37u, 0x0121DA3Bu, 0x0021DA6Du, 0x0121DA75u, 0x0021DA76u,
    0x0121DA84u, 0x0021DA85u, 0x0121DA9Bu, 0x0021DAA0u, 0x0121DAA1u, 0x0021DAB0u, 0x0121E000u, 0x0021E007u,
    0x0121E008u, 0x0021E019u, 0x0121E01Bu, 0x0021E022u, 0x0121E023u, 0x0021E025u, 0x0121E026u, 0x0021E02Bu,
    0x0121E08Fu, 0x0021E090u, 0x0121E130u, 0x0021E137u, 0x0121E2AEu, 0x0021E2AFu, 0x0121E2ECu, 0x0021E2F0u,
    0x00C1E2FFu, 0x0021E300u, 0x0121E4ECu, 0x0021E4F0u, 0x0121E5EEu, 0x0021E5F0u, 0x0121E6E3u, 0x0021E6E4u,
    0x0121E6E6u, 0x0021E6E7u, 0x0121E6EEu, 0x0021E6F0u, 0x0121E6F5u, 0x0021E6F6u, 0x0041E800u, 0x0121E8D0u,
    0x0041E8D7u, 0x0121E944u, 0x0041E94Bu, 0x0061EC70u, 0x0041ECC0u, 0x0061ED00u, 0x0041ED50u, 0x0061EE00u,
    0x01C1EEF0u, 0x0061EEF2u, 0x0041EF00u, 0x01C1F000u, 0x0021F02Cu, 0x01C1F030u, 0x0021F094u, 0x01C1F0A0u,
    0x0021F0AFu, 0x01C1F0B1u, 0x0021F0C0u, 0x01C1F0C1u, 0x0021F0D0u, 0x01C1F0D1u, 0x0021F0F6u, 0x0081F100u,
    0x01C1F10Bu, 0x0021F110u, 0x01C1F12Fu, 0x0021F130u, 0x01C1F16Au, 0x0021F170u, 0x01C1F1ADu, 0x0021F1AEu,
    0x01C1F260u, 0x0021F266u, 0x01C1F300u, 0x0021F6D9u, 0x01C1F6DCu, 0x0021F6EDu, 0x01C1F6F0u, 0x0021F6FDu,
    0x01C1F700u, 0x0021F7DAu, 0x01C1F7E0u, 0x0021F7ECu, 0x01C1F7F0u, 0x0021F7F1u, 0x01C1F800u, 0x0021F80Cu,
    0x01C1F810u, 0x0021F848u, 0x01C1F850u, 0x0021F85Au, 0x01C1F860u, 0x0021F888u, 0x01C1F890u, 0x0021F8AEu,
    0x01C1F8B0u, 0x0021F8BCu, 0x01C1F8C0u, 0x0021F8C2u, 0x01C1F8D0u, 0x0021F8D9u, 0x01C1F900u, 0x0021FA58u,
    0x01C1FA60u, 0x0021FA6Eu, 0x01C1FA70u, 0x0021FA7Du, 0x01C1FA80u, 0x0021FA8Bu, 0x01C1FA8Eu, 0x0021FAC7u,
    0x01C1FAC8u, 0x0021FAC9u, 0x01C1FACDu, 0x0021FADDu, 0x01C1FADFu, 0x0021FAEBu, 0x01C1FAEFu, 0x0021FAF9u,
    0x01C1FB00u, 0x0021FB93u, 0x01C1FB94u, 0x0081FBF0u, 0x01C1FBFAu, 0x0021FBFBu, 0x0141FFFEu, 0x00220000u,
    0x0142FFFEu, 0x00230000u, 0x0143FFFEu, 0x00240000u, 0x0144FFFEu, 0x00250000u, 0x0145FFFEu, 0x00260000u,
    0x0146FFFEu, 0x00270000u, 0x0147FFFEu, 0x00280000u, 0x0148FFFEu, 0x00290000u, 0x0149FFFEu, 0x002A0000u,
    0x014AFFFEu, 0x002B0000u, 0x014BFFFEu, 0x002C0000u, 0x014CFFFEu, 0x002D0000u, 0x014DFFFEu, 0x012E0100u,
    0x014E01F0u, 0x002E1000u, 0x014EFFFEu, 0x002F0000u, 0x014FFFFEu, 0x00300000u, 0x0150FFFEu
};

/// The Bidi_Class of a code point, as one of the Bd* values.
uint bidiClass(uint cp)
{
    uint c = min(cp, 0x10FFFFu);
    uint lo = 0u;
    uint hi = 1263u;
    for (uint step = 0u; step < 12u; step++) {
        if (hi - lo <= 1u) break;
        uint mid = (lo + hi) >> 1u;
        if ((BidiRuns[mid] & 0x1FFFFFu) <= c) lo = mid; else hi = mid;
    }
    return BidiRuns[lo] >> 21u;
}

/// Adds a code point to the run (cut at BidiMost).
public void bidiPush(inout BidiRun r, uint cp)
{
    if (r.count >= BidiMost) return;
    r.cls[r.count] = bidiClass(cp);
    r.count++;
}

bool bdIsolate(uint c) { return c == BdLRI || c == BdRLI || c == BdFSI; }
bool bdNeutral(uint c) { return c == BdB || c == BdS || c == BdWS || c == BdON || c == BdLRI || c == BdRLI || c == BdFSI || c == BdPDI; }

/// P2, P3 over [a, b): 0 or 1 from the first strong class outside any isolate, 2 if there is none.
uint bidiParaLevel(BidiRun r, uint a, uint b)
{
    uint depth = 0u;
    for (uint i = a; i < b; i++) {
        uint c = r.cls[i];
        if (bdIsolate(c)) depth++;
        else if (c == BdPDI) { if (depth > 0u) depth--; }
        else if (depth == 0u && c == BdL) return 0u;
        else if (depth == 0u && (c == BdR || c == BdAL)) return 1u;
    }
    return 2u;
}

// W1-W7, N1, N2, I1, I2 over the isolating run sequence seq[0..m) at embedding level e.
void bdResolveSeq(inout BidiRun r, uint m, uint e, uint sos, uint eos)
{
    // W1
    uint prev = sos;
    for (uint k = 0u; k < m; k++) {
        if (r.type[k] == BdNSM) r.type[k] = (bdIsolate(prev) || prev == BdPDI) ? BdON : prev;
        prev = r.type[k];
    }
    // W2, W3 and the strong class W7 looks back for
    uint strong = sos;
    for (uint k = 0u; k < m; k++) {
        uint t = r.type[k];
        if (t == BdL || t == BdR || t == BdAL) strong = t;
        else if (t == BdEN && strong == BdAL) r.type[k] = BdAN;
    }
    for (uint k = 0u; k < m; k++) if (r.type[k] == BdAL) r.type[k] = BdR;
    // W4
    for (uint k = 1u; k + 1u < m; k++) {
        uint t = r.type[k];
        uint a = r.type[k - 1u];
        uint b = r.type[k + 1u];
        if (t == BdES && a == BdEN && b == BdEN) r.type[k] = BdEN;
        else if (t == BdCS && a == b && (a == BdEN || a == BdAN)) r.type[k] = a;
    }
    // W5
    uint k5 = 0u;
    for (uint step = 0u; step < 128u; step++) {
        if (k5 >= m) break;
        if (r.type[k5] == BdET) {
            uint j = k5;
            while (j < m && r.type[j] == BdET) j++;
            if ((k5 > 0u && r.type[k5 - 1u] == BdEN) || (j < m && r.type[j] == BdEN))
                for (uint q = k5; q < j; q++) r.type[q] = BdEN;
            k5 = j;
        } else k5++;
    }
    // W6
    for (uint k = 0u; k < m; k++) {
        uint t = r.type[k];
        if (t == BdES || t == BdET || t == BdCS) r.type[k] = BdON;
    }
    // W7
    uint last = sos;
    for (uint k = 0u; k < m; k++) {
        uint t = r.type[k];
        if (t == BdL || t == BdR) last = t;
        else if (t == BdEN && last == BdL) r.type[k] = BdL;
    }
    // N1, N2
    uint kn = 0u;
    for (uint step = 0u; step < 128u; step++) {
        if (kn >= m) break;
        if (bdNeutral(r.type[kn])) {
            uint j = kn;
            while (j < m && bdNeutral(r.type[j])) j++;
            uint a = kn > 0u ? r.type[kn - 1u] : sos;
            uint b = j < m ? r.type[j] : eos;
            if (a == BdEN || a == BdAN) a = BdR;
            if (b == BdEN || b == BdAN) b = BdR;
            uint d = a == b ? a : ((e & 1u) == 1u ? BdR : BdL);
            for (uint q = kn; q < j; q++) r.type[q] = d;
            kn = j;
        } else kn++;
    }
    // I1, I2
    for (uint k = 0u; k < m; k++) {
        uint c = r.type[k];
        uint l = e;
        if ((e & 1u) == 0u) { if (c == BdR) l = e + 1u; else if (c == BdAN || c == BdEN) l = e + 2u; }
        else if (c == BdL || c == BdEN || c == BdAN) l = e + 1u;
        r.level[r.seq[k]] = l;
    }
}

/// Resolves the levels of the run: r.para (from `forced`, BidiAuto to find it) and r.level[i] for each code point.
public void bidiResolve(inout BidiRun r, uint forced)
{
    uint n = r.count;
    // isolate matching
    uint stack[128];
    uint sp = 0u;
    for (uint i = 0u; i < n; i++) r.pair[i] = n;
    for (uint i = 0u; i < n; i++) {
        uint c = r.cls[i];
        if (bdIsolate(c)) { stack[sp] = i; sp++; }
        else if (c == BdPDI && sp > 0u) { sp--; r.pair[stack[sp]] = i; r.pair[i] = stack[sp]; }
    }
    uint para = forced;
    if (para > 1u) { para = bidiParaLevel(r, 0u, n); if (para > 1u) para = 0u; }
    r.para = para;
    // explicit levels: only the isolates change them
    uint cur = para;
    sp = 0u;
    for (uint i = 0u; i < n; i++) {
        uint c = r.cls[i];
        if (bdIsolate(c)) {
            r.level[i] = cur;
            uint d = c;
            if (c == BdFSI) d = bidiParaLevel(r, i + 1u, r.pair[i]) == 1u ? BdRLI : BdLRI;
            uint nl = d == BdRLI ? ((cur + 1u) | 1u) : ((cur + 2u) & ~1u);
            stack[sp] = cur; sp++;
            if (nl <= 125u) cur = nl;
        } else if (c == BdPDI && r.pair[i] < n) {
            if (sp > 0u) { sp--; cur = stack[sp]; }
            r.level[i] = cur;
        } else r.level[i] = cur;
    }
    // isolating run sequences; order[] holds "done" until bidiLine
    for (uint i = 0u; i < n; i++) r.order[i] = 0u;
    for (uint s = 0u; s < n; s++) {
        uint cs = r.cls[s];
        if (r.order[s] != 0u || cs == BdBN || (cs == BdPDI && r.pair[s] < n)) continue;
        uint m = 0u;
        uint i = s;
        for (uint run = 0u; run < 128u; run++) {
            uint lv = r.level[i];
            uint j = i;
            uint iso = n;
            while (j < n) {
                uint cj = r.cls[j];
                if (cj != BdBN) {
                    if (r.level[j] != lv) break;
                    r.seq[m] = j; m++;
                    r.order[j] = 1u;
                    if (bdIsolate(cj) && r.pair[j] < n) { iso = j; break; }
                }
                j++;
            }
            if (iso == n) break;
            i = r.pair[iso];
        }
        // sos and eos from the neighbours' levels
        uint e = r.level[r.seq[0]];
        uint first = r.seq[0];
        uint lastc = r.seq[m - 1u];
        uint before = para;
        for (uint q = first; q > 0u; q--) if (r.cls[q - 1u] != BdBN) { before = r.level[q - 1u]; break; }
        uint after = para;
        if (!(bdIsolate(r.cls[lastc]) && r.pair[lastc] >= n))
            for (uint q = lastc + 1u; q < n; q++) if (r.cls[q] != BdBN) { after = r.level[q]; break; }
        for (uint k = 0u; k < m; k++) r.type[k] = r.cls[r.seq[k]];
        bdResolveSeq(r, m, e, (max(e, before) & 1u) == 1u ? BdR : BdL, (max(e, after) & 1u) == 1u ? BdR : BdL);
    }
    for (uint i = 0u; i < n; i++) if (r.cls[i] == BdBN) r.level[i] = i > 0u ? r.level[i - 1u] : para;
}

/// L1 and L2 over the line [a, b) of a resolved run: r.order[v] is the logical index shown at visual place v
/// (v < b - a); r.level is left as resolved, the line's L1 levels are only used for the order.
public void bidiLine(inout BidiRun r, uint a, uint b)
{
    uint len = b - a;
    bool trailing = true;
    for (uint i = b; i > a; i--) {
        uint c = r.cls[i - 1u];
        uint l = r.level[i - 1u];
        if (c == BdB || c == BdS) { l = r.para; trailing = true; }
        else if (trailing && (c == BdWS || c == BdFSI || c == BdLRI || c == BdRLI || c == BdPDI || c == BdBN)) l = r.para;
        else trailing = false;
        r.type[i - 1u - a] = l;
    }
    uint hi = 0u;
    uint lo = 255u;
    for (uint k = 0u; k < len; k++) {
        r.order[k] = a + k;
        hi = max(hi, r.type[k]);
        if ((r.type[k] & 1u) == 1u) lo = min(lo, r.type[k]);
    }
    if (lo > hi) return;
    for (uint l = hi; l >= lo; l--) {
        uint k = 0u;
        for (uint step = 0u; step < 128u; step++) {
            if (k >= len) break;
            if (r.type[r.order[k] - a] >= l) {
                uint j = k;
                while (j < len && r.type[r.order[j] - a] >= l) j++;
                for (uint x = 0u; x < (j - k) / 2u; x++) {
                    uint t = r.order[k + x];
                    r.order[k + x] = r.order[j - 1u - x];
                    r.order[j - 1u - x] = t;
                }
                k = j;
            } else k++;
        }
        if (l == lo) break;
    }
}
