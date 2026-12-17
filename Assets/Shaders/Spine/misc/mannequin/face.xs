module misc.mannequin.face;

// Stylized anime-realist fighter face (Bloodstained / FF8 / Nier aesthetic), locked to head.xs:
//   u = x / 0.060 (mirrored via abs(u)): inner eye ~0.20, eye center ~0.46, outer eye ~0.72
//   v = (h - 1.646) / 0.075: eye center 0.00, brow +0.20, nose tip -0.30,
//                            nose underside -0.38, mouth line -0.59, under-lip hollow -0.68

float sdSeg(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * h);
}

float2 quadBez(float2 a, float2 b, float2 c, float t)
{
    float it = 1.0 - t;
    return it * it * a + 2.0 * it * t * b + t * t * c;
}

float2 sdQuadBezT(float2 p, float2 a, float2 b, float2 c)
{
    float bestD = 1e6;
    float bestT = 0.0;
    float2 prev = a;
    for (int k = 1; k <= 10; k++) {
        float t1 = float(k) / 10.0;
        float2 curr = quadBez(a, b, c, t1);
        float2 pa = p - prev, ba = curr - prev;
        float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        float d = length(pa - ba * h);
        if (d < bestD) {
            bestD = d;
            bestT = (float(k - 1) + h) / 10.0;
        }
        prev = curr;
    }
    return float2(bestD, bestT);
}

float3 evalFaceSvg(float2 uv, float3 baseSkin)
{
    float aa = max(length(fwidth(uv)) * 0.85, 0.0035);
    float3 col = baseSkin;

    float2 m = float2(abs(uv.x), uv.y);

    // Warm peach-sienna painterly shadow palette (matches shadeAnimeSkin!)
    float3 warmShadow = baseSkin * float3(0.76, 0.56, 0.52);
    float3 deepShadow = baseSkin * float3(0.62, 0.40, 0.37);

    // ── 0. Subtle Sculptural Orbital & Nose-Bridge Shading (seats features INTO the 3D face!) ──
    // Soft warm eyeshadow / orbital depth above the eye and into the inner brow/nose root
    float innerOrbitD = length((m - float2(0.24, 0.085)) / float2(0.15, 0.13));
    col = lerp(col, warmShadow, exp(-innerOrbitD * innerOrbitD * 2.2) * 0.34);

    float lidShadeD = length((m - float2(0.46, 0.075)) / float2(0.27, 0.12));
    col = lerp(col, warmShadow, exp(-lidShadeD * lidShadeD * 2.6) * 0.24);

    // Subtle painterly side-of-nose-bridge shadow on the +x (shadow) side of the nose
    float bridgeSide = smoothstep(0.00, 0.055, uv.x) * (1.0 - smoothstep(0.07, 0.16, uv.x))
                     * smoothstep(-0.34, -0.18, uv.y) * (1.0 - smoothstep(0.02, 0.14, uv.y));
    col = lerp(col, warmShadow, bridgeSide * 0.36);

    // ── 1. Fierce, Sleek Semi-Realistic Anime Eyes (Miriam / FF8 style) ────────────────────
    // Wider set & horizontally sleek (flatter lower lid, partially hooded sharp iris!)
    float2 ec = float2(0.460, 0.000);
    float2 ep = m - ec;
    float tilt = 0.045; // sharp, poised upward slant toward temples
    float ct = cos(tilt), st = sin(tilt);
    float2 er = float2(ep.x * ct + ep.y * st, -ep.x * st + ep.y * ct);

    // Sleek almond aperture: crisp sculpted upper arch, flatter lower lid (Miriam / FF8)
    float2 inC  = float2(-0.242, -0.022);
    float2 outC = float2( 0.258,  0.024);
    float2 upCt = float2( 0.006,  0.188);
    float2 loCt = float2( 0.014, -0.088);

    float sx = saturate((er.x - inC.x) / (outC.x - inC.x));
    float yUp = quadBez(inC, upCt, outC, sx).y;
    float yLo = quadBez(inC, loCt, outC, sx).y;

    float eyeAp = max(max(inC.x - er.x, er.x - outC.x), max(er.y - yUp, yLo - er.y));
    float eyeMask = 1.0 - smoothstep(-aa, aa, eyeAp);

    if (eyeMask > 0.001) {
        // Warm porcelain sclera with crisp upper-lid cast shadow + soft pink inner caruncle
        float lidShadow = smoothstep(yUp, yUp - 0.060, er.y);
        float3 sclera = lerp(float3(0.72, 0.68, 0.76), float3(0.98, 0.96, 0.97), lidShadow);
        float caruncle = 1.0 - smoothstep(0.015, 0.055, length(er - (inC + float2(0.018, 0.004))));
        sclera = lerp(sclera, float3(0.86, 0.62, 0.62), caruncle * 0.65);

        // Sharp, focused iris tucked ~22% under the upper eyelid (poised adult fighter gaze!)
        float2 ic = float2(0.008, 0.014);
        float2 ip = (er - ic) / float2(0.106, 0.114);
        float irisR = length(ip);
        float irisD = (irisR - 1.0) * 0.108;
        float irisMask = 1.0 - smoothstep(-aa, aa, irisD);

        // Rich multi-layered amethyst-indigo iris with delicate radial fibers
        float ang = atan2(ip.y, ip.x);
        float fibers = 0.5 + 0.5 * sin(ang * 18.0 + sin(ang * 7.0) * 1.4);
        float gradV = saturate((ip.y + 1.0) * 0.5);
        float3 irisLo  = float3(0.58, 0.36, 0.88);
        float3 irisMid = float3(0.24, 0.14, 0.46);
        float3 irisHi  = float3(0.055, 0.038, 0.115);
        float3 irisCol = lerp(irisLo, irisMid, smoothstep(0.05, 0.48, gradV));
        irisCol = lerp(irisCol, irisHi, smoothstep(0.42, 0.78, gradV));
        irisCol += float3(0.14, 0.10, 0.24) * fibers * (1.0 - gradV) * smoothstep(0.35, 0.85, irisR);

        // Luminous lower-iris crescent
        float glowD = length((ip - float2(0.0, -0.46)) / float2(0.68, 0.34));
        irisCol += float3(0.28, 0.18, 0.42) * exp(-glowD * glowD * 2.4);

        // Crisp dark pupil
        float pupilD = (length((er - (ic + float2(0.0, 0.002))) / float2(0.042, 0.050)) - 1.0) * 0.046;
        float pupilMask = 1.0 - smoothstep(-aa, aa, pupilD);
        irisCol = lerp(irisCol, float3(0.018, 0.012, 0.032), pupilMask);

        // Crisp dark limbal ring
        float ringMask = smoothstep(-0.022, -0.002, irisD) * irisMask;
        irisCol = lerp(irisCol, float3(0.025, 0.018, 0.048), ringMask * 0.92);

        // Upper-lid cast shadow across the top of the iris
        irisCol *= lerp(0.58, 1.0, smoothstep(yUp, yUp - 0.055, er.y));

        // Sharp offset primary catchlight (same directional key on both eyes!)
        float2 hlOff = float2(uv.x >= 0.0 ? -0.038 : 0.035, 0.028);
        float hlD = length((er - (ic + hlOff)) / float2(0.022, 0.025)) - 1.0;
        float hlMask = 1.0 - smoothstep(-aa * 10.0, aa * 10.0, hlD);
        irisCol = lerp(irisCol, float3(1.0, 0.99, 1.0), hlMask * 0.98);

        // Tiny secondary lower-opposite sparkle
        float2 hl2Off = float2(uv.x >= 0.0 ? 0.034 : -0.036, -0.040);
        float hl2D = length((er - (ic + hl2Off)) / float2(0.012, 0.012)) - 1.0;
        float hl2Mask = 1.0 - smoothstep(-aa * 12.0, aa * 12.0, hl2D);
        irisCol = lerp(irisCol, float3(0.92, 0.84, 1.0), hl2Mask * 0.85);

        col = lerp(col, lerp(sclera, irisCol, irisMask), eyeMask);
    }

    // Crisp dark upper eyeliner + sleek tapered outer wing
    float2 upStroke = sdQuadBezT(er, float2(-0.246, -0.022), float2(0.010, 0.198), float2(0.295, 0.048));
    float upThick = lerp(0.007, 0.022, smoothstep(0.0, 0.72, upStroke.y))
                  * (1.0 - 0.70 * smoothstep(0.76, 1.0, upStroke.y));
    float upLash = 1.0 - smoothstep(upThick - aa, upThick + aa, upStroke.x);
    col = lerp(col, float3(0.032, 0.022, 0.038), upLash);

    // 4 crisp individual outer eyelashes fanning off the upper lid (key Bloodstained / anime-realist detail!)
    float lashMask = 0.0;
    {
        float d1 = sdSeg(er, float2(0.088, 0.084), float2(0.148, 0.130));
        float d2 = sdSeg(er, float2(0.148, 0.072), float2(0.218, 0.116));
        float d3 = sdSeg(er, float2(0.200, 0.054), float2(0.274, 0.090));
        float d4 = sdSeg(er, float2(0.240, 0.034), float2(0.306, 0.060));
        float dMin = min(min(d1, d2), min(d3, d4));
        lashMask = 1.0 - smoothstep(0.0055 - aa, 0.0055 + aa, dMin);
    }
    col = lerp(col, float3(0.035, 0.024, 0.042), lashMask * 0.88);

    // Crisp subtle lower lash line along outer 65% of lower lid
    float2 loStroke = sdQuadBezT(er, float2(-0.060, -0.050), float2(0.125, -0.045), float2(0.258, 0.024));
    float loThick = lerp(0.0025, 0.0085, smoothstep(0.0, 0.85, loStroke.y));
    float loLash = 1.0 - smoothstep(loThick - aa, loThick + aa, loStroke.x);
    col = lerp(col, float3(0.10, 0.065, 0.085), loLash * 0.72);

    // Clear crisp double-eyelid crease sitting closely above the upper lash
    float2 crease = sdQuadBezT(er, float2(-0.208, 0.032), float2(0.015, 0.216), float2(0.228, 0.094));
    float creaseMask = 1.0 - smoothstep(0.005 - aa, 0.005 + aa, crease.x);
    col = lerp(col, deepShadow, creaseMask * 0.72);

    // ── 2. Sharp, Confident Eyebrows (closer to eyes, fierce focused slant like Miriam!) ───
    float2 brow = sdQuadBezT(m, float2(0.145, 0.155), float2(0.455, 0.222), float2(0.755, 0.192));
    float browW = lerp(0.014, 0.004, smoothstep(0.15, 1.0, brow.y))
                * smoothstep(0.0, 0.12, brow.y);
    float browMask = 1.0 - smoothstep(browW - aa, browW + aa, brow.x);
    col = lerp(col, float3(0.055, 0.040, 0.058), browMask * 0.88);

    // ── 3. Sculpted 3D Nose Cast Shadow, Delicate Nostrils & Bridge Highlight (v ~ -0.30) ──
    // Crisp warm-terracotta cast shadow wedge directly beneath the nose tip (shifted toward +x shadow side!)
    float2 noseShP = (uv - float2(0.018, -0.355)) / float2(0.095, 0.048);
    float noseShMask = exp(-dot(noseShP, noseShP) * 2.1) * smoothstep(-0.425, -0.360, uv.y) * smoothstep(-0.265, -0.335, uv.y);
    col = lerp(col, deepShadow, noseShMask * 0.78);

    // Two tiny, delicate sculpted nostril shadows flanking the septum
    float nosL = length((uv - float2(-0.058, -0.345)) / float2(0.024, 0.011));
    float nosR = length((uv - float2( 0.058, -0.345)) / float2(0.026, 0.012));
    float nosMask = max(exp(-nosL * nosL * 2.6), exp(-nosR * nosR * 2.4));
    col = lerp(col, deepShadow * 0.82, nosMask * 0.55);

    // Crisp light ridge along nose bridge + delicate tip specular
    float bridgeHi = exp(-pow((uv.x + 0.012) / 0.026, 2.0))
                   * smoothstep(-0.34, -0.24, uv.y) * (1.0 - smoothstep(-0.05, 0.08, uv.y));
    float tipHi = exp(-dot((uv - float2(-0.008, -0.295)) / float2(0.032, 0.028), (uv - float2(-0.008, -0.295)) / float2(0.032, 0.028)) * 2.6);
    col = lerp(col, min(col + float3(0.06, 0.05, 0.045), float3(1.0)), saturate(bridgeHi * 0.42 + tipHi * 0.65));

    // ── 4. Natural Sculpted Flesh-Toned Lips (NO dark sticker! Miriam-style mouth & under-lip shadow!) ──
    // Mouth line at v = -0.585 (compact philtrum close under nose!)
    float lipHalfW = 0.215;
    float lipS = saturate(m.x / lipHalfW);
    float lipFade = 1.0 - smoothstep(0.175, 0.225, m.x);

    float bowPeak = exp(-pow((m.x - 0.048) / 0.046, 2.0)) * 0.018;
    float yUpperTop = -0.578 + (0.028 + bowPeak) * (1.0 - lipS * lipS);
    // Poised, calm horizontal mouth line with subtle M-curve and tiny corner tuck
    float yPart     = quadBez(float2(0.0, -0.588), float2(0.105, -0.582), float2(lipHalfW, -0.592), lipS).y;
    float yLowerBot = -0.586 - 0.056 * pow(max(1.0 - lipS * lipS, 0.0), 0.78);

    float insideLipX = m.x - lipHalfW;
    float upLipSd = max(insideLipX, max(m.y - yUpperTop, yPart - m.y));
    float loLipSd = max(insideLipX, max(m.y - yPart, yLowerBot - m.y));
    // Soft feathered edges so lips feel sculpted out of skin, NOT pasted on!
    float upLipMask = (1.0 - smoothstep(-0.016, 0.016, upLipSd)) * lipFade;
    float loLipMask = (1.0 - smoothstep(-0.018, 0.018, loLipSd)) * lipFade;

    // Natural warm rosy-peach lip tint (close to skin value, slightly warmer/rosier!)
    float3 upLipCol = baseSkin * float3(0.92, 0.71, 0.69);
    float3 loLipCol = baseSkin * float3(0.96, 0.76, 0.74);
    // Soft luminous sheen on fuller lower lip pillow
    float lipSpecD = length((m - float2(0.025, -0.612)) / float2(0.075, 0.018));
    loLipCol = lerp(loLipCol, min(baseSkin + float3(0.07, 0.05, 0.04), float3(1.0)), exp(-lipSpecD * lipSpecD * 2.2) * 0.55);

    col = lerp(col, upLipCol, upLipMask * 0.62);
    col = lerp(col, loLipCol, loLipMask * 0.58);

    // Crisp delicate mouth parting line + tiny dark corner dimples
    float2 mouthLine = sdQuadBezT(m, float2(0.0, -0.588), float2(0.105, -0.582), float2(lipHalfW, -0.592));
    float mThick = lerp(0.0065, 0.0032, smoothstep(0.15, 0.85, mouthLine.y));
    // Slight thicker dark accent right at mouth corners and center Cupid dip
    float cornerDot = exp(-dot((m - float2(lipHalfW - 0.006, -0.591)) / float2(0.016, 0.010), (m - float2(lipHalfW - 0.006, -0.591)) / float2(0.016, 0.010)) * 2.5);
    float mouthMask = 1.0 - smoothstep(mThick - aa, mThick + aa, mouthLine.x);
    col = lerp(col, deepShadow * 0.66, saturate(mouthMask * 0.85 + cornerDot * 0.55));

    // Crisp warm-terracotta shadow crescent directly under the lower lip (gives instant 3D lip volume!)
    float2 underLip = sdQuadBezT(m, float2(0.0, -0.658), float2(0.068, -0.654), float2(0.132, -0.638));
    float underMask = 1.0 - smoothstep(0.014 - aa * 2.0, 0.014 + aa * 2.0, underLip.x);
    col = lerp(col, deepShadow, underMask * 0.56);

    // Soft warm peach-rose cheek warmth (subtle, natural)
    float cheekD = length((m - float2(0.54, -0.24)) / float2(0.24, 0.13));
    col = lerp(col, col * float3(1.01, 0.92, 0.90), exp(-cheekD * cheekD * 2.2) * 0.22);

    return col;
}
