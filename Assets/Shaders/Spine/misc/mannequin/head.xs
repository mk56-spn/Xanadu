module misc.mannequin.head;
use engine.view;
use misc.mannequin.data;
use misc.mannequin.rig;
use misc.mannequin.face;
use misc.mannequin.stage;

// Hand-sculpted 3D stylized anime-realist head, face, and layered bangs/face-framing locks
// (Bloodstained / FF8 / Nier aesthetic).
//
// Right half of the head (9 columns x 16 rows, mirrored seamlessly across x = 0 to 16 around),
// sculpted explicitly by anatomical landmark in metres:
//   x >= 0 : half-width toward character's left (mirrored for character's right)
//   h      : height above floor (converted to engine y = -h)
//   z      : depth (-z is front toward viewer, +z is back of cranium)

public component MannequinHead {
    uint patches;
    uint pad0;
    uint pad1;
    uint pad2;
}

public component MannequinBangs {
    uint locks;
    uint pad0;
    uint pad1;
    uint pad2;
}

/// Returns one hand-sculpted right-half head vertex in rest space: (x, -h, z).
float3 headRightPos(int row, int col)
{
    int r = clamp(row, 0, 15);
    int c = clamp(col, 0, 8);
    float3 p = float3(0.0, 1.64, 0.0);

    if (r == 0) {
        // Row 0: Neck join ring — tucked cleanly inside neck cylinder
        if      (c == 0) p = float3(0.0000, 1.5840, -0.0200);
        else if (c == 1) p = float3(0.0110, 1.5840, -0.0175);
        else if (c == 2) p = float3(0.0205, 1.5850, -0.0110);
        else if (c == 3) p = float3(0.0265, 1.5860, -0.0010);
        else if (c == 4) p = float3(0.0290, 1.5880,  0.0095);
        else if (c == 5) p = float3(0.0270, 1.5900,  0.0210);
        else if (c == 6) p = float3(0.0215, 1.5920,  0.0310);
        else if (c == 7) p = float3(0.0120, 1.5930,  0.0375);
        else             p = float3(0.0000, 1.5940,  0.0400);
    } else if (r == 1) {
        // Row 1: Chin underside / Crisp submental jaw shadow plane
        if      (c == 0) p = float3(0.0000, 1.5725, -0.0645);
        else if (c == 1) p = float3(0.0095, 1.5745, -0.0620);
        else if (c == 2) p = float3(0.0235, 1.5805, -0.0490);
        else if (c == 3) p = float3(0.0370, 1.5895, -0.0305);
        else if (c == 4) p = float3(0.0450, 1.5995, -0.0095);
        else if (c == 5) p = float3(0.0435, 1.6035,  0.0135);
        else if (c == 6) p = float3(0.0360, 1.6055,  0.0365);
        else if (c == 7) p = float3(0.0210, 1.6065,  0.0525);
        else             p = float3(0.0000, 1.6075,  0.0585);
    } else if (r == 2) {
        // Row 2: Poised rounded-V chin tip -> clean anime-realist jawline -> soft jaw corner (gonion)
        if      (c == 0) p = float3(0.0000, 1.5760, -0.0765);
        else if (c == 1) p = float3(0.0100, 1.5780, -0.0735);
        else if (c == 2) p = float3(0.0255, 1.5855, -0.0610);
        else if (c == 3) p = float3(0.0415, 1.5955, -0.0410);
        else if (c == 4) p = float3(0.0500, 1.6065, -0.0145);
        else if (c == 5) p = float3(0.0510, 1.6115,  0.0125);
        else if (c == 6) p = float3(0.0440, 1.6150,  0.0410);
        else if (c == 7) p = float3(0.0265, 1.6170,  0.0630);
        else             p = float3(0.0000, 1.6180,  0.0715);
    } else if (r == 3) {
        // Row 3: Defined mentolabial chin hollow (center) -> smooth confident lower cheek
        if      (c == 0) p = float3(0.0000, 1.5860, -0.0732);
        else if (c == 1) p = float3(0.0115, 1.5870, -0.0722);
        else if (c == 2) p = float3(0.0285, 1.5930, -0.0652);
        else if (c == 3) p = float3(0.0445, 1.6025, -0.0478);
        else if (c == 4) p = float3(0.0530, 1.6125, -0.0205);
        else if (c == 5) p = float3(0.0545, 1.6180,  0.0110);
        else if (c == 6) p = float3(0.0485, 1.6220,  0.0445);
        else if (c == 7) p = float3(0.0295, 1.6245,  0.0710);
        else             p = float3(0.0000, 1.6255,  0.0810);
    } else if (r == 4) {
        // Row 4: Plush lower lip pillow -> full smooth lower cheek
        if      (c == 0) p = float3(0.0000, 1.5935, -0.0802);
        else if (c == 1) p = float3(0.0118, 1.5940, -0.0768);
        else if (c == 2) p = float3(0.0285, 1.5990, -0.0688);
        else if (c == 3) p = float3(0.0455, 1.6080, -0.0535);
        else if (c == 4) p = float3(0.0550, 1.6180, -0.0255);
        else if (c == 5) p = float3(0.0570, 1.6245,  0.0100);
        else if (c == 6) p = float3(0.0510, 1.6290,  0.0475);
        else if (c == 7) p = float3(0.0310, 1.6320,  0.0775);
        else             p = float3(0.0000, 1.6330,  0.0885);
    } else if (r == 5) {
        // Row 5: Tucked mouth parting line -> mouth corner -> mid-cheek fullness
        if      (c == 0) p = float3(0.0000, 1.5995, -0.0762);
        else if (c == 1) p = float3(0.0115, 1.6000, -0.0752);
        else if (c == 2) p = float3(0.0268, 1.6042, -0.0708);
        else if (c == 3) p = float3(0.0460, 1.6135, -0.0580);
        else if (c == 4) p = float3(0.0565, 1.6235, -0.0300);
        else if (c == 5) p = float3(0.0590, 1.6305,  0.0090);
        else if (c == 6) p = float3(0.0530, 1.6360,  0.0500);
        else if (c == 7) p = float3(0.0325, 1.6395,  0.0825);
        else             p = float3(0.0000, 1.6410,  0.0945);
    } else if (r == 6) {
        // Row 6: Sculpted upper lip / Cupid's bow -> barrel of muzzle -> smooth cheek curve
        if      (c == 0) p = float3(0.0000, 1.6055, -0.0805);
        else if (c == 1) p = float3(0.0115, 1.6060, -0.0778);
        else if (c == 2) p = float3(0.0275, 1.6108, -0.0732);
        else if (c == 3) p = float3(0.0460, 1.6200, -0.0615);
        else if (c == 4) p = float3(0.0575, 1.6290, -0.0345);
        else if (c == 5) p = float3(0.0605, 1.6365,  0.0080);
        else if (c == 6) p = float3(0.0545, 1.6425,  0.0520);
        else if (c == 7) p = float3(0.0340, 1.6465,  0.0860);
        else             p = float3(0.0000, 1.6485,  0.0985);
    } else if (r == 7) {
        // Row 7: Crisp subnasale (nose underside) -> buttery-smooth cheek transition (zero diagonal pinch!)
        if      (c == 0) p = float3(0.0000, 1.6140, -0.0770);
        else if (c == 1) p = float3(0.0108, 1.6155, -0.0770);
        else if (c == 2) p = float3(0.0275, 1.6195, -0.0755);
        else if (c == 3) p = float3(0.0460, 1.6258, -0.0648);
        else if (c == 4) p = float3(0.0585, 1.6340, -0.0380);
        else if (c == 5) p = float3(0.0615, 1.6425,  0.0075);
        else if (c == 6) p = float3(0.0560, 1.6495,  0.0535);
        else if (c == 7) p = float3(0.0350, 1.6540,  0.0885);
        else             p = float3(0.0000, 1.6560,  0.1010);
    } else if (r == 8) {
        // Row 8: Defined stylized nose tip -> smooth cheek fullness -> cheekbone peak
        if      (c == 0) p = float3(0.0000, 1.6215, -0.0905);
        else if (c == 1) p = float3(0.0098, 1.6222, -0.0776);
        else if (c == 2) p = float3(0.0275, 1.6270, -0.0760);
        else if (c == 3) p = float3(0.0455, 1.6325, -0.0660);
        else if (c == 4) p = float3(0.0590, 1.6395, -0.0405);
        else if (c == 5) p = float3(0.0625, 1.6490,  0.0070);
        else if (c == 6) p = float3(0.0570, 1.6565,  0.0545);
        else if (c == 7) p = float3(0.0360, 1.6615,  0.0905);
        else             p = float3(0.0000, 1.6640,  0.1030);
    } else if (r == 9) {
        // Row 9: Crisp narrow nose bridge -> lower eyelid rim -> upper cheekbone
        if      (c == 0) p = float3(0.0000, 1.6330, -0.0835);
        else if (c == 1) p = float3(0.0080, 1.6335, -0.0758);
        else if (c == 2) p = float3(0.0270, 1.6352, -0.0752);
        else if (c == 3) p = float3(0.0445, 1.6388, -0.0668);
        else if (c == 4) p = float3(0.0590, 1.6460, -0.0425);
        else if (c == 5) p = float3(0.0630, 1.6565,  0.0070);
        else if (c == 6) p = float3(0.0580, 1.6645,  0.0550);
        else if (c == 7) p = float3(0.0365, 1.6695,  0.0910);
        else             p = float3(0.0000, 1.6720,  0.1035);
    } else if (r == 10) {
        // Row 10: Nasion -> recessed inner eye orbit -> eyeball center -> outer eye -> temple
        if      (c == 0) p = float3(0.0000, 1.6440, -0.0748);
        else if (c == 1) p = float3(0.0115, 1.6435, -0.0715);
        else if (c == 2) p = float3(0.0275, 1.6440, -0.0738);
        else if (c == 3) p = float3(0.0435, 1.6455, -0.0665);
        else if (c == 4) p = float3(0.0585, 1.6540, -0.0435);
        else if (c == 5) p = float3(0.0630, 1.6650,  0.0070);
        else if (c == 6) p = float3(0.0580, 1.6730,  0.0550);
        else if (c == 7) p = float3(0.0370, 1.6780,  0.0905);
        else             p = float3(0.0000, 1.6805,  0.1030);
    } else if (r == 11) {
        // Row 11: Hooded upper eyelid shelf (overhangs eye slightly for poised fighter gaze!)
        if      (c == 0) p = float3(0.0000, 1.6565, -0.0778);
        else if (c == 1) p = float3(0.0130, 1.6560, -0.0762);
        else if (c == 2) p = float3(0.0285, 1.6565, -0.0772);
        else if (c == 3) p = float3(0.0440, 1.6575, -0.0695);
        else if (c == 4) p = float3(0.0585, 1.6655, -0.0435);
        else if (c == 5) p = float3(0.0630, 1.6750,  0.0075);
        else if (c == 6) p = float3(0.0580, 1.6825,  0.0540);
        else if (c == 7) p = float3(0.0370, 1.6875,  0.0885);
        else             p = float3(0.0000, 1.6900,  0.1005);
    } else if (r == 12) {
        // Row 12: Prominent sculptural brow ridge overhang -> temple
        if      (c == 0) p = float3(0.0000, 1.6720, -0.0820);
        else if (c == 1) p = float3(0.0145, 1.6725, -0.0810);
        else if (c == 2) p = float3(0.0295, 1.6740, -0.0790);
        else if (c == 3) p = float3(0.0440, 1.6745, -0.0695);
        else if (c == 4) p = float3(0.0575, 1.6790, -0.0420);
        else if (c == 5) p = float3(0.0625, 1.6875,  0.0085);
        else if (c == 6) p = float3(0.0570, 1.6945,  0.0525);
        else if (c == 7) p = float3(0.0360, 1.6990,  0.0850);
        else             p = float3(0.0000, 1.7015,  0.0965);
    } else if (r == 13) {
        // Row 13: Forehead curving cleanly under layered bangs
        if      (c == 0) p = float3(0.0000, 1.7040, -0.0775);
        else if (c == 1) p = float3(0.0155, 1.7040, -0.0758);
        else if (c == 2) p = float3(0.0295, 1.7045, -0.0705);
        else if (c == 3) p = float3(0.0425, 1.7055, -0.0585);
        else if (c == 4) p = float3(0.0525, 1.7085, -0.0325);
        else if (c == 5) p = float3(0.0580, 1.7130,  0.0110);
        else if (c == 6) p = float3(0.0515, 1.7165,  0.0490);
        else if (c == 7) p = float3(0.0320, 1.7195,  0.0760);
        else             p = float3(0.0000, 1.7205,  0.0855);
    } else if (r == 14) {
        // Row 14: Upper cranium dome
        if      (c == 0) p = float3(0.0000, 1.7350, -0.0470);
        else if (c == 1) p = float3(0.0125, 1.7350, -0.0455);
        else if (c == 2) p = float3(0.0240, 1.7355, -0.0410);
        else if (c == 3) p = float3(0.0340, 1.7365, -0.0315);
        else if (c == 4) p = float3(0.0405, 1.7375, -0.0110);
        else if (c == 5) p = float3(0.0415, 1.7395,  0.0155);
        else if (c == 6) p = float3(0.0365, 1.7405,  0.0400);
        else if (c == 7) p = float3(0.0220, 1.7415,  0.0565);
        else             p = float3(0.0000, 1.7420,  0.0625);
    } else {
        // Row 15: Crown apex
        p = float3(0.0000, 1.7540, 0.0080);
    }

    return float3(p.x, -p.y, p.z);
}

/// Evaluates rest-space position for any signed column (-8..+8) so normal derivatives are seamless across x = 0.
float3 headSignedPos(int row, int scol)
{
    int c = abs(scol);
    if (c > 8) c = 16 - c;
    float3 p = headRightPos(row, c);
    if (scol < 0) p.x = -p.x;
    return p;
}

/// Smooth anatomical grid normal at (row, scol), guaranteed symmetric across x = 0 and seamless across patches.
float3 headRestNormal(int row, int scol)
{
    if (row >= 15) return float3(0.0, -1.0, 0.0);

    float3 pL = headSignedPos(row, scol - 1);
    float3 pR = headSignedPos(row, scol + 1);
    float3 dCol = pR - pL;

    float3 pD = headSignedPos(max(row - 1, 0), scol);
    float3 pU = headSignedPos(min(row + 1, 15), scol);
    float3 dRow = pU - pD;

    float3 n = cross(dCol, dRow);
    float len = length(n);
    return len > 1e-7 ? (n / len) : float3(0.0, 0.0, -1.0);
}

/// Anatomical AO: warm shadow pockets under brow overhang, under nose tip, chin hollow, and bangs cast shadow.
float headBakedAo(int row, int col)
{
    float ao = 1.0;
    if (row == 0) ao = 0.72;
    else if (row == 1) ao = 0.88;
    else if (row == 3 && col <= 1) ao = 0.92;   // under-lip / chin hollow depth
    else if (row == 7 && col == 0) ao = 0.86;   // crisp shadow directly beneath nose tip
    else if (row == 7 && col == 1) ao = 0.92;   // subtle nostril wing recess
    else if (row == 10 && col == 1) ao = 0.90;  // inner orbital socket recess
    else if (row == 11 && col <= 2) ao = 0.93;  // brow-hood shadow over upper eyelid
    else if (row == 12 && col <= 3) ao = 0.90;  // soft shadow cast by layered bangs across upper brow
    else if (row >= 13) ao = 0.78;              // bangs shadow across upper forehead
    return ao;
}

/// Shared painterly anime-realist skin lighting (Bloodstained / FF8 warm peach-terracotta shadow ramp).
public float3 shadeAnimeSkin(float3 albedo, float3 n, float3 toEye, float shadeAo, float faceMask)
{
    float3 keyDir  = normalize(float3(-0.46, -0.56, -0.69));
    float3 fillDir = normalize(float3( 0.68, -0.20, -0.70));
    float3 rimDir  = normalize(float3( 0.25, -0.48,  0.84));

    float ndl = dot(n, keyDir);
    float keySoft = saturate((ndl + 0.34) / 1.34);
    float keyBand = smoothstep(0.14, 0.80, keySoft);
    float lightT = lerp(keySoft, keyBand, 0.32);

    // Rich warm peach-terracotta shadow tint
    float3 shadowTint = float3(0.68, 0.44, 0.41);
    float3 midTint    = float3(0.92, 0.71, 0.64);
    float3 litTint    = float3(1.03, 0.98, 0.95);

    float3 ramp = lerp(shadowTint, midTint, smoothstep(0.0, 0.52, lightT));
    ramp = lerp(ramp, litTint, smoothstep(0.45, 1.0, lightT));

    float aoAmt = saturate(1.0 - shadeAo);
    float3 aoTint = lerp(float3(1.0, 1.0, 1.0), float3(0.76, 0.52, 0.48), aoAmt * 0.95);

    float fillTerm = saturate(dot(n, fillDir) * 0.5 + 0.5);
    float ndv = saturate(dot(n, toEye));
    float fresnel = pow(1.0 - ndv, 3.2);
    float rimTerm = pow(saturate(dot(n, rimDir) * 0.5 + 0.5), 2.0) * fresnel;

    float3 lit = albedo * ramp * aoTint;
    lit += albedo * float3(0.07, 0.05, 0.07) * fillTerm;

    float3 hKey = normalize(keyDir + toEye);
    float spec = pow(saturate(dot(n, hKey)), 32.0) * (1.0 - 0.72 * faceMask);
    lit += float3(0.10, 0.08, 0.07) * spec;
    lit += float3(0.18, 0.14, 0.22) * rimTerm * 0.42;

    // Subtle Bloodstained-style warm dark-umber silhouette contour along grazing cheek/jawline edges
    float ink = smoothstep(0.16, 0.40, pow(1.0 - ndv, 3.6)) * (0.35 + 0.45 * faceMask);
    lit = lerp(lit, lit * float3(0.42, 0.26, 0.26), ink * 0.65);

    return lit;
}

/// Evaluates one hand-sculpted layered 3D anime hair lock centerline + half-width + ridge thickness.
/// Returns float4(x, -h, z, width) for lock `lockId` (0..10) at parameter t in [0..1] (0=crown, 1=sharp V-tip).
float4 hairLockCurve(uint lockId, float t)
{
    // Cubic-like smooth blend across 4 hand-sculpted control points per lock (x, h, z, halfWidth)
    float4 p0 = float4(0.0, 1.752, -0.010, 0.014);
    float4 p1 = float4(0.0, 1.720, -0.078, 0.017);
    float4 p2 = float4(0.0, 1.675, -0.089, 0.014);
    float4 p3 = float4(0.0, 1.636, -0.088, 0.0005);

    if (lockId == 0u) {
        // Lock 0: Hero center-sweeping bang arching cleanly OVER the crown dome from the whorl!
        p0 = float4( 0.002, 1.768,  0.005, 0.015);
        p1 = float4( 0.008, 1.752, -0.086, 0.026);
        p2 = float4( 0.001, 1.686, -0.097, 0.018);
        p3 = float4(-0.011, 1.634, -0.090, 0.0005);
    } else if (lockId == 1u) {
        // Lock 1: Inner-left bang arching over crown dome inward toward nose bridge
        p0 = float4( 0.006, 1.768,  0.005, 0.015);
        p1 = float4( 0.032, 1.748, -0.080, 0.025);
        p2 = float4( 0.024, 1.684, -0.093, 0.016);
        p3 = float4( 0.009, 1.644, -0.087, 0.0005);
    } else if (lockId == 2u) {
        // Lock 2: Inner-right bang arching over crown dome to reveal right eye & brow
        p0 = float4(-0.006, 1.768,  0.005, 0.015);
        p1 = float4(-0.028, 1.748, -0.080, 0.025);
        p2 = float4(-0.033, 1.686, -0.092, 0.016);
        p3 = float4(-0.025, 1.652, -0.086, 0.0005);
    } else if (lockId == 3u) {
        // Lock 3: Outer-left brow sweep curving smoothly from crown whorl over left temple
        p0 = float4( 0.010, 1.767,  0.006, 0.016);
        p1 = float4( 0.056, 1.742, -0.066, 0.026);
        p2 = float4( 0.058, 1.676, -0.078, 0.017);
        p3 = float4( 0.047, 1.632, -0.072, 0.0005);
    } else if (lockId == 4u) {
        // Lock 4: Outer-right brow sweep curving smoothly from crown whorl over right temple
        p0 = float4(-0.010, 1.767,  0.006, 0.016);
        p1 = float4(-0.056, 1.742, -0.066, 0.026);
        p2 = float4(-0.058, 1.676, -0.078, 0.017);
        p3 = float4(-0.046, 1.634, -0.072, 0.0005);
    } else if (lockId == 5u) {
        // Lock 5: Left cheek-hugging face-framing lock curving smoothly from crown down cheek & jawline
        p0 = float4( 0.014, 1.766,  0.008, 0.016);
        p1 = float4( 0.074, 1.728, -0.044, 0.027);
        p2 = float4( 0.060, 1.624, -0.056, 0.018);
        p3 = float4( 0.039, 1.546, -0.046, 0.0005);
    } else if (lockId == 6u) {
        // Lock 6: Right cheek-hugging face-framing lock curving smoothly from crown down cheek & jawline
        p0 = float4(-0.014, 1.766,  0.008, 0.016);
        p1 = float4(-0.074, 1.728, -0.044, 0.027);
        p2 = float4(-0.060, 1.624, -0.056, 0.018);
        p3 = float4(-0.039, 1.548, -0.046, 0.0005);
    } else if (lockId == 7u) {
        // Lock 7: Left fuller outer side lock curving from crown to frame neck & collarbone
        p0 = float4( 0.016, 1.764,  0.014, 0.017);
        p1 = float4( 0.084, 1.712, -0.016, 0.027);
        p2 = float4( 0.071, 1.594, -0.025, 0.019);
        p3 = float4( 0.077, 1.512, -0.032, 0.0008);
    } else if (lockId == 8u) {
        // Lock 8: Right fuller outer side lock curving from crown to frame neck & collarbone
        p0 = float4(-0.016, 1.764,  0.014, 0.017);
        p1 = float4(-0.084, 1.712, -0.016, 0.027);
        p2 = float4(-0.071, 1.594, -0.025, 0.019);
        p3 = float4(-0.077, 1.514, -0.032, 0.0008);
    } else if (lockId == 9u) {
        // Lock 9: Delicate thin wispy accent strand from crown across left brow
        p0 = float4( 0.004, 1.767,  0.003, 0.010);
        p1 = float4( 0.042, 1.746, -0.076, 0.013);
        p2 = float4( 0.044, 1.682, -0.088, 0.008);
        p3 = float4( 0.035, 1.648, -0.082, 0.0004);
    } else {
        // Lock 10: Delicate thin wispy accent strand from crown across right brow
        p0 = float4(-0.004, 1.767,  0.003, 0.010);
        p1 = float4(-0.042, 1.746, -0.076, 0.013);
        p2 = float4(-0.044, 1.682, -0.088, 0.008);
        p3 = float4(-0.033, 1.650, -0.082, 0.0004);
    }

    float it = 1.0 - t;
    float4 c = it * it * it * p0
             + 3.0 * it * it * t * p1
             + 3.0 * it * t * t * p2
             + t * t * t * p3;
    return float4(c.x, -c.y, c.z, c.w);
}

/// Spawns both the sculpted head and the layered 3D anime bangs/locks (safe across hot-reloads).
system mannequin_head_start
    once
{
    list uint spawned[2];
    if (spawned[0] == 0u || !has<MannequinHead>(spawned[0] - 1u)) {
        let headEnt = spawn;
        add MannequinHead(patches: 4u, pad0: 0u, pad1: 0u, pad2: 0u) to headEnt;
        add Target(stageTarget()) to headEnt;
        spawned[0] = headEnt.id + 1u;
    }
    if (spawned[1] == 0u || !has<MannequinBangs>(spawned[1] - 1u)) {
        let bangsEnt = spawn;
        add MannequinBangs(locks: 11u, pad0: 0u, pad1: 0u, pad2: 0u) to bangsEnt;
        add Target(stageTarget()) to bangsEnt;
        spawned[1] = bangsEnt.id + 1u;
    }
}

/// Emits the hand-sculpted head in 4 meshlet patches (80 corners, 120 triangles each).
system mannequin_head_mesh
    after mannequin_rig
    each meshlet m (81 corners, 128 triangles) of entity e (in MannequinHead mh)
    parts mh.patches
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    if (view == 0u || m.part >= mh.patches) {
        m.setCounts(0u, 0u);
        return;
    }

    m.setCounts(80u, 120u);

    bool isLeft = (m.part & 1u) != 0u;
    int colBase = (m.part >= 2u) ? 4 : 0;

    View v = get<View>(view - 1u);
    BoneMat headM = mannequin_rig.skin[BoneHead];

    for (uint idx = m.thread; idx < 80u; idx += 32u) {
        int r = int(idx / 5u);
        int lc = int(idx % 5u);
        int c = colBase + lc;
        int scol = isLeft ? -c : c;

        float3 pRest = headSignedPos(r, scol);
        float3 nRest = headRestNormal(r, scol);

        float3 wp = matPoint(headM, pRest);
        float3 wn = normalize(matDir(headM, nRest));

        // Front-plane face UV locked to sculpted landmarks:
        //   eye center h=1.644 -> v=0.00, brow h=1.672 -> v=+0.37,
        //   nose tip h=1.6215 -> v=-0.30, mouth line h=1.5995 -> v=-0.59, chin h=1.576 -> v=-0.91
        float h = -pRest.y;
        float2 uv = float2(pRest.x / 0.060, (h - 1.644) / 0.075);

        float fm = 0.0;
        if (r >= 1 && r <= 13) {
            if (c <= 3) fm = 1.0;
            else if (c == 4) fm = 0.0;
            if (r == 1 || r == 13) fm *= 0.25;
        }

        float ao = headBakedAo(r, c);
        m.setCorner(idx, viewClip(v, wp), uv, float2(MatSkin, ao), float2(fm, 0.0), wp, wn);
    }

    for (uint q = m.thread; q < 60u; q += 32u) {
        uint r = q / 4u;
        uint lc = q % 4u;
        uint a = r * 5u + lc;
        uint b = a + 1u;
        uint d = a + 5u;
        uint c_pt = d + 1u;

        if (!isLeft) {
            m.setTriangle(q * 2u,      a, b, c_pt);
            m.setTriangle(q * 2u + 1u, a, c_pt, d);
        } else {
            m.setTriangle(q * 2u,      a, c_pt, b);
            m.setTriangle(q * 2u + 1u, a, d, c_pt);
        }
    }
}

/// Renders the sculpted head with warm Bloodstained/FF8 painterly skin lighting + crisp vector features.
[Opaque]
system mannequin_head_look
    each fragment px of entity e (in MannequinHead mh)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 toEye = normalize(v.eye.xyz - wp);

    float3 dpx = ddx(wp);
    float3 dpy = ddy(wp);
    float3 flatN = cross(dpx, dpy);
    float flatLen = length(flatN);
    flatN = flatLen > 1e-8 ? (flatN / flatLen) : normalize(px.normal);

    float3 smoothN = normalize(px.normal);
    if (dot(smoothN, toEye) < 0.0) smoothN = -smoothN;
    if (dot(flatN, smoothN) < 0.0) flatN = -flatN;

    float shadeAo = saturate(px.local.y);
    float faceMask = saturate(px.rectSize.x);
    float facetAmt = lerp(0.08, 0.0, faceMask);
    float3 n = normalize(lerp(smoothN, flatN, facetAmt));

    float3 skinBase = float3(0.95, 0.85, 0.79);
    float3 faceAlbedo = evalFaceSvg(px.uv, skinBase);
    float3 albedo = lerp(skinBase, faceAlbedo, faceMask);

    float3 col = shadeAnimeSkin(albedo, n, toEye, shadeAo, faceMask);
    col = applyMist(col, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}

/// Emits 11 hand-sculpted layered 3D anime bangs & cheek-hugging locks (each is a 3D chevron ribbon!).
system mannequin_bangs_mesh
    after mannequin_rig
    each meshlet m (32 corners, 48 triangles) of entity e (in MannequinBangs mb)
    parts mb.locks
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    if (view == 0u || m.part >= mb.locks) {
        m.setCounts(0u, 0u);
        return;
    }

    // 3 cross-section vertices (left edge, raised 3D spine ridge, right edge) x 8 rows = 24 verts, 28 tris
    m.setCounts(24u, 28u);

    View v = get<View>(view - 1u);
    BoneMat headM = mannequin_rig.skin[BoneHead];

    // Head center for radial outward direction
    float3 headCenter = float3(0.0, -1.655, 0.005);

    for (uint idx = m.thread; idx < 24u; idx += 32u) {
        uint row = idx / 3u;
        uint col = idx % 3u; // 0 = left edge, 1 = raised center ridge, 2 = right edge
        float t = float(row) / 7.0;

        float4 cur = hairLockCurve(m.part, t);
        float4 prv = hairLockCurve(m.part, max(t - 0.04, 0.0));
        float4 nxt = hairLockCurve(m.part, min(t + 0.04, 1.0));

        float3 center = cur.xyz;
        float hw = cur.w;
        float3 tangent = normalize(nxt.xyz - prv.xyz);

        // Outward normal from head center orthogonalized against strand tangent
        float3 rad = center - headCenter;
        float3 outN = normalize(rad - tangent * dot(rad, tangent));
        float3 side = normalize(cross(tangent, outN));

        // 3D chevron cross-section: sits flush at crown whorl (t=0) and rises smoothly into sculpted strand volume!
        float uCross = float(col) - 1.0; // -1, 0, +1
        float rootTaper = smoothstep(0.0, 0.32, t);
        float ridgeLift = ((col == 1u) ? (hw * 0.36) : (-hw * 0.12)) * rootTaper;
        float3 pRest = center + side * (uCross * hw) + outN * ridgeLift;

        // Angled strand normals so left/right halves of each lock catch distinct specular sheen!
        float3 nRest = normalize(outN + side * (uCross * 0.45 * rootTaper));

        float3 wp = matPoint(headM, pRest);
        float3 wn = normalize(matDir(headM, nRest));

        float ridgeHint = (col == 1u) ? 1.0 : 0.25;
        float ao = lerp(0.76, 1.0, smoothstep(0.0, 0.45, t));
        m.setCorner(idx, viewClip(v, wp), float2(float(col) * 0.5, t), float2(MatHair, ao), float2(t, ridgeHint), wp, wn);
    }

    for (uint q = m.thread; q < 14u; q += 32u) {
        uint r = q / 2u;
        uint lc = q % 2u;
        uint a = r * 3u + lc;
        uint b = a + 1u;
        uint d = a + 3u;
        uint c_pt = d + 1u;
        m.setTriangle(q * 2u,      a, b, c_pt);
        m.setTriangle(q * 2u + 1u, a, c_pt, d);
    }
}

/// Shared Bloodstained-style textured anime hair shader used by BOTH the sculpted 3D bangs (head.xs)
/// and the crown/back/side hair (play.xs) so the entire hairstyle reads as one seamless, strand-textured piece.
public float3 shadeAnimeHair(float3 n, float3 toEye, float strandPhase, float strandT, float haloT, float ridge, float edgeDark, float ao)
{
    float3 keyDir = normalize(float3(-0.46, -0.58, -0.67));
    float3 rimDir = normalize(float3( 0.28, -0.55,  0.79));

    float keyTerm = saturate(dot(n, keyDir) * 0.55 + 0.45);
    float rimFill = saturate(dot(n, rimDir) * 0.50 + 0.50);
    float hemi = saturate(-n.y * 0.5 + 0.5);
    float ndv = saturate(dot(n, toEye));
    float fresnel = pow(1.0 - ndv, 2.8);

    // Multi-frequency painterly vertical hair-strand striations (seamless across wrapped phase!)
    float w = sin(strandT * 9.0) * 0.65;
    float fine = 0.5 + 0.5 * sin(strandPhase + w);
    float micro = 0.5 + 0.5 * sin(strandPhase * 2.5 - w * 1.3);
    float stria = lerp(fine, fine * micro, 0.38);

    // Sleek jet-black hair shifting subtly to deep twilight-plum toward the tips
    float3 hairBase = lerp(float3(0.025, 0.024, 0.036), float3(0.064, 0.041, 0.095), smoothstep(0.35, 1.0, strandT));
    // Dark-strand fiber contrast inside the base albedo so strands read clearly from every angle
    hairBase *= lerp(0.74, 1.22, stria);

    float3 lit = hairBase * (
        float3(0.56, 0.53, 0.68) * lerp(0.72, 1.18, hemi)
        + float3(1.16, 1.08, 1.28) * keyTerm
        + float3(0.28, 0.24, 0.42) * rimFill
    );

    // Crisp Bloodstained-style glossy anisotropic hair highlight ribbon curving continuously around the whole crown!
    float haloLit   = lerp(0.48, 1.05, keyTerm) * lerp(0.78, 1.12, hemi);
    float haloBand  = exp(-pow((haloT - 0.34) / 0.12, 2.0)) * (0.32 + 0.68 * stria) * (0.58 + 0.42 * ridge);
    float haloBand2 = exp(-pow((strandT - 0.58) / 0.17, 2.0)) * (0.28 + 0.72 * stria) * 0.30;
    float3 hKey = normalize(keyDir + toEye);
    float spec = pow(saturate(dot(n, hKey)), 24.0) * (0.45 + 0.55 * stria);

    lit += float3(0.25, 0.24, 0.35) * haloBand * haloLit;
    lit += float3(0.15, 0.13, 0.25) * (haloBand2 + spec * 0.68);
    lit += float3(0.18, 0.15, 0.28) * fresnel * 0.48;

    return lit * edgeDark * lerp(0.82, 1.04, ao);
}

/// Glossy Bloodstained-style layered anime hair shader for the 11 sculpted bangs & cheek-framing locks.
[Opaque]
system mannequin_bangs_look
    each fragment px of entity e (in MannequinBangs mb)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 toEye = normalize(v.eye.xyz - wp);
    float3 n = normalize(px.normal);
    if (dot(n, toEye) < 0.0) n = -n;

    float strandU = px.uv.x; // 0..1 across lock width
    float strandT = px.uv.y; // 0..1 from crown whorl to sharp V-tip
    float ridge = px.rectSize.y;
    float ao = saturate(px.local.y);

    float edge = smoothstep(0.0, 0.14, strandU) * smoothstep(1.0, 0.86, strandU);
    float rootBlend = smoothstep(0.08, 0.34, strandT);
    float edgeDark = lerp(1.0, lerp(0.48, 1.05, edge), rootBlend);

    float3 lit = shadeAnimeHair(n, toEye, strandU * 28.0, strandT, strandT, ridge, edgeDark, ao);
    float3 col = applyMist(lit, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}
