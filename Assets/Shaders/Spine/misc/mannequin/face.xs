module misc.mannequin.face;

// Stylized PS1 / anime fighter SVG-style vector face (Signalis / BlazBlue / FF8 proportions):
//   - Eyes positioned at true anime vertical height (~57% down from crown, v ~ +0.01)
//   - Bold, expressive stylized almond-anime graphic eyes (NOT tiny slits, NOT Roblox dots!)
//   - Crisp tapered upper lash arch with cat-eye wing, open sclera, tall deep-amethyst iris,
//     sharp specular highlight, subtle lower lash accent
//   - Clean slim eyebrows, ultra-subtle underside shadow reinforcing the 3D sculpted PS1 nose,
//     and a compact poised mouth positioned close under the nose.
//
// Face UV coordinates (face_cy = 1.661, face_hx = 0.072, face_hy = 0.081):
//   u in [-1, 1] (mirrored via abs(u)), v in [-1, 1] (chin -1.00, mouth -0.55, nose -0.26, eyes +0.01, brows +0.34)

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
    float aa = max(length(fwidth(uv)) * 0.85, 0.0045);
    float3 col = baseSkin;

    float2 m = float2(abs(uv.x), uv.y);

    // ── 1. Expressive Stylized Anime / PS1 Fighter Eyes ────────────────────────────────────
    // Centered at (0.435, 0.015) — one full eye-width apart, right on the 57% anime eye line!
    float2 ec = float2(0.435, 0.015);
    float2 ep = m - ec;
    float tilt = 0.065; // subtle confident cat-eye lift toward temples
    float ct = cos(tilt), st = sin(tilt);
    float2 er = float2(ep.x * ct + ep.y * st, -ep.x * st + ep.y * ct);

    // Tall, sharp, stylized BlazBlue / Signalis eye aperture
    float2 inC  = float2(-0.225, -0.042);
    float2 outC = float2( 0.235,  0.008);
    float2 upCt = float2( 0.015,  0.235);
    float2 loCt = float2( 0.008, -0.145);

    float sx = saturate((er.x - inC.x) / (outC.x - inC.x));
    float yUp = quadBez(inC, upCt, outC, sx).y;
    float yLo = quadBez(inC, loCt, outC, sx).y;

    float eyeAp = max(max(inC.x - er.x, er.x - outC.x), max(er.y - yUp, yLo - er.y));
    float eyeMask = 1.0 - smoothstep(-aa, aa, eyeAp);

    if (eyeMask > 0.001) {
        // Clean porcelain sclera with crisp upper-lid cast shadow
        float lidShadow = smoothstep(yUp, yUp - 0.082, er.y);
        float3 sclera = lerp(float3(0.70, 0.68, 0.78), float3(0.96, 0.96, 0.99), lidShadow);

        // Tall expressive anime-fighter iris (deep obsidian top -> luminous amethyst-violet bottom)
        float2 ic = float2(-0.008, -0.010);
        float2 ip = (er - ic) / float2(0.125, 0.148);
        float irisD = (length(ip) - 1.0) * 0.130;
        float irisMask = 1.0 - smoothstep(-aa, aa, irisD);

        float gradV = saturate((ip.y + 1.0) * 0.5);
        float3 irisLo = float3(0.46, 0.24, 0.68);
        float3 irisMid = float3(0.16, 0.08, 0.28);
        float3 irisHi = float3(0.035, 0.025, 0.075);
        float3 irisCol = lerp(irisLo, irisMid, smoothstep(0.08, 0.45, gradV));
        irisCol = lerp(irisCol, irisHi, smoothstep(0.40, 0.78, gradV));

        // Crisp dark pupil
        float pupilD = (length((er - (ic + float2(0.0, 0.006))) / float2(0.056, 0.072)) - 1.0) * 0.060;
        float pupilMask = 1.0 - smoothstep(-aa, aa, pupilD);
        irisCol = lerp(irisCol, float3(0.012, 0.008, 0.024), pupilMask);

        // Strong dark limbal ring framing the iris
        float ringMask = smoothstep(-0.028, -0.003, irisD) * irisMask;
        irisCol = lerp(irisCol, float3(0.020, 0.014, 0.040), ringMask * 0.92);

        // Crisp offset primary catchlight (same directional key on both eyes!)
        float2 hlOff = float2(uv.x >= 0.0 ? -0.052 : 0.044, 0.046);
        float hlD = length((er - (ic + hlOff)) / float2(0.030, 0.036)) - 1.0;
        float hlMask = 1.0 - smoothstep(-aa * 10.0, aa * 10.0, hlD);
        irisCol = lerp(irisCol, float3(0.99, 0.98, 1.0), hlMask * 0.98);

        // Tiny secondary lower-opposite amethyst glint
        float2 hl2Off = float2(uv.x >= 0.0 ? 0.044 : -0.048, -0.056);
        float hl2D = length((er - (ic + hl2Off)) / float2(0.015, 0.015)) - 1.0;
        float hl2Mask = 1.0 - smoothstep(-aa * 12.0, aa * 12.0, hl2D);
        irisCol = lerp(irisCol, float3(0.88, 0.74, 1.0), hl2Mask * 0.80);

        col = lerp(col, lerp(sclera, irisCol, irisMask), eyeMask);
    }

    // Bold graphic upper eyeliner + crisp tapered cat-eye flick!
    float2 upStroke = sdQuadBezT(er, float2(-0.232, -0.044), float2(0.025, 0.252), float2(0.305, 0.046));
    float upThick = lerp(0.012, 0.040, smoothstep(0.0, 0.70, upStroke.y))
                  * (1.0 - 0.65 * smoothstep(0.74, 1.0, upStroke.y));
    float upLash = 1.0 - smoothstep(upThick - aa, upThick + aa, upStroke.x);
    col = lerp(col, float3(0.020, 0.016, 0.032), upLash);

    // Subtle crisp lower-outer lash accent
    float2 loStroke = sdQuadBezT(er, float2(0.000, -0.080), float2(0.145, -0.072), float2(0.242, 0.008));
    float loThick = lerp(0.003, 0.013, smoothstep(0.0, 0.85, loStroke.y));
    float loLash = 1.0 - smoothstep(loThick - aa, loThick + aa, loStroke.x);
    col = lerp(col, float3(0.05, 0.04, 0.08), loLash * 0.80);

    // Crisp subtle double-eyelid crease line above the upper lash
    float2 crease = sdQuadBezT(er, float2(-0.165, 0.080), float2(0.015, 0.215), float2(0.195, 0.118));
    float creaseMask = 1.0 - smoothstep(0.005 - aa, 0.005 + aa, crease.x);
    col = lerp(col, baseSkin * 0.70, creaseMask * 0.58);

    // ── 2. Clean Tapered Anime Eyebrows ────────────────────────────────────────────────────
    float2 brow = sdQuadBezT(m, float2(0.175, 0.290), float2(0.455, 0.345), float2(0.715, 0.305));
    float browW = lerp(0.016, 0.005, smoothstep(0.15, 1.0, brow.y))
                * smoothstep(0.0, 0.08, brow.y);
    float browMask = 1.0 - smoothstep(browW - aa, browW + aa, brow.x);
    col = lerp(col, float3(0.030, 0.025, 0.045), browMask * 0.90);

    // ── 3. Subtle Underside Accent under the 3D Sculpted PS1 Nose Tip (v ~ -0.32) ──────────
    float noseD = sdSeg(uv, float2(-0.018, -0.335), float2(0.024, -0.345));
    float noseMask = 1.0 - smoothstep(0.007 - aa, 0.007 + aa, noseD);
    col = lerp(col, baseSkin * 0.68, noseMask * 0.42);

    // ── 4. Sculpted Stylized SVG Lips (Cupid's bow upper lip + fuller lower lip pillow!) ───
    // Half-width ~ 0.195 in face UV; center parting line at v = -0.605 (aligned to mouth row y=1.620)
    float lipS = saturate(m.x / 0.195);
    float lipCornerFade = 1.0 - smoothstep(0.185, 0.205, m.x);

    // Upper lip arch with crisp subtle Cupid's bow dip at center (m.x = 0)
    float bowPeak = exp(-pow((m.x - 0.055) / 0.055, 2.0)) * 0.022;
    float yUpperTop = -0.598 + (0.032 + bowPeak) * (1.0 - lipS * lipS);
    float yPart     = quadBez(float2(0.0, -0.605), float2(0.095, -0.613), float2(0.195, -0.595), lipS).y;
    // Fuller curved lower lip pillow
    float yLowerBot = -0.603 - 0.054 * pow(max(1.0 - lipS * lipS, 0.0), 0.78);

    // Signed masks for upper & lower lip SVG fills
    float insideLipX = m.x - 0.195;
    float upLipSd = max(insideLipX, max(m.y - yUpperTop, yPart - m.y));
    float loLipSd = max(insideLipX, max(m.y - yPart, yLowerBot - m.y));
    float upLipMask = (1.0 - smoothstep(-aa, aa, upLipSd)) * lipCornerFade;
    float loLipMask = (1.0 - smoothstep(-aa, aa, loLipSd)) * lipCornerFade;

    // Subtle shadow crescent directly beneath the fuller lower lip
    float2 underLip = sdQuadBezT(m, float2(0.0, -0.665), float2(0.060, -0.663), float2(0.115, -0.649));
    float underMask = 1.0 - smoothstep(0.012 - aa, 0.012 + aa, underLip.x);
    col = lerp(col, baseSkin * 0.76, underMask * 0.42);

    // Rich muted dusty-plum / rose-berry lip palette (fits black-to-purple dress & porcelain skin!)
    float3 upLipCol = float3(0.46, 0.22, 0.30);
    float3 loLipCol = float3(0.58, 0.30, 0.39);
    // Soft vertical gradient + subtle satin sheen on lower lip
    float loV = saturate((m.y - yLowerBot) / max(yPart - yLowerBot, 1e-4));
    loLipCol = lerp(loLipCol * 0.86, loLipCol * 1.12, smoothstep(0.15, 0.75, loV));
    float lipSpecD = length((m - float2(0.035, -0.627)) / float2(0.068, 0.016)) - 1.0;
    float lipSpec = (1.0 - smoothstep(-aa * 10.0, aa * 10.0, lipSpecD)) * loLipMask;
    loLipCol = lerp(loLipCol, float3(0.86, 0.68, 0.76), lipSpec * 0.48);

    col = lerp(col, upLipCol, upLipMask * 0.88);
    col = lerp(col, loLipCol, loLipMask * 0.86);

    // Crisp mouth parting line & subtle corner pinch separating upper and lower lips
    float2 mouthLine = sdQuadBezT(m, float2(0.0, -0.605), float2(0.095, -0.613), float2(0.198, -0.595));
    float mThick = lerp(0.0085, 0.0035, smoothstep(0.20, 1.0, mouthLine.y));
    float mouthMask = 1.0 - smoothstep(mThick - aa, mThick + aa, mouthLine.x);
    col = lerp(col, float3(0.16, 0.06, 0.11), mouthMask * 0.90);

    // Subtle cool-rose blush under outer eye corners (adds anime warmth without doll cheeks)
    float cheekD = length((m - float2(0.54, -0.20)) / float2(0.22, 0.11));
    col = lerp(col, col * float3(0.99, 0.90, 0.93), exp(-cheekD * cheekD * 2.4) * 0.24);

    return col;
}
