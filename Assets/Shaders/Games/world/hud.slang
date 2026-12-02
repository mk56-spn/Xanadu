// The HUD: the crosshair, your health, the clock and the place you're nearest, and how to play. Then the graph.

static const uint Crosshair = 0, Stats = 1, Clock = 2, Hint = 3;

float2 hudSize(uint part) => float2[4](float2(40), float2(460, 64), float2(520, 52), float2(760, 52))[part];

[Draw(shade: hudLook, blend: mix, copies: 4)]
ItemVertex hud(ItemVertex v)
{
    float s = v.rest.size.y / 1080;
    float2 size = hudSize(copy);
    float2 anchor = float2[4](float2(0), float2(-0.5, 0.5), float2(-0.5, -0.5), float2(0))[copy];
    float2 from = float2[4](float2(0), float2(28 + 230, -28 - 32), float2(28 + 260, 28 + 26), float2(0, 90))[copy];
    float2 middle = v.rest.position + anchor * v.rest.size + from * s;
    v.local = (v.uv - 0.5) * size;
    v.position = middle + v.local * s;
    v.depth = -2000;
    return v;
}

Text placeName(uint k) => k == Town ? text("THE TOWN") : k == VillageA ? text("UPPER VILLAGE") : k == VillageB ? text("RIVER VILLAGE")
    : k == Hamlet ? text("THE HAMLET") : k == Castle ? text("THE CASTLE") : k == Tower ? text("THE WATCHTOWER")
    : k == Windmill ? text("THE WINDMILL") : k == Stones ? text("THE STONES") : k == Ruin ? text("THE OLD CHAPEL")
    : k == Oak ? text("THE GREAT OAK") : text("THE TARN");

/// The place you're nearest, if it's near enough to name.
uint nearestPlace()
{
    float best = 1e9;
    uint found = Sites;
    float2 at = player.at.xz;
    for (uint k = 0; k < Sites; k++)
    {
        float d = distance(at, sites[k].at) - sites[k].radius;
        if (d < best)
        {
            best = d;
            found = k;
        }
    }
    if (abs(at.x - FallX) < 500 && fromRiver(at) < 400)
        return Sites + 1;
    return best < 900 ? found : Sites;
}

float4 hudLook(ItemInput i)
{
    float2 p = i.local;
    colour c = colours.transparent;
    if (copy == Crosshair)
    {
        float cross = max(Box(float2(12, 2), 1).filled(p, 1), Box(float2(2, 12), 1).filled(p, 1));
        float gap = Circle(4).filled(p, 1);
        c.paint(cross * (1 - gap), colour(1, 1, 1, 0.7));
        return c;
    }
    if (copy == Hint && cursor.captured)
        return c;
    float2 size = hudSize(copy);
    let pill = Box(size, 12).measured(p);
    c.paint(pill.filled(1.2), colour(0.04, 0.045, 0.05, 0.62));
    Player pl = player;
    if (copy == Stats)
    {
        Text health = text("HEALTH ").appended(uint(max(pl.health, 0)));
        c.paint(Label(health, 24).moved(float2(-140, 0)).filled(p), pl.health < 30 ? colours.coral : colours.white);
        c.paint(Label(text("FRAGS ").appended(pl.frags), 24).moved(float2(10, 0)).filled(p), colours.white);
        c.paint(Label(text("DEATHS ").appended(pl.deaths), 24).moved(float2(150, 0)).filled(p), colours.white.withAlpha(0.6));
        return c;
    }
    if (copy == Hint)
    {
        c.paint(Label(text("CLICK TO PLAY"), 22).moved(float2(-250, 0)).filled(p), colours.white.withAlpha(0.5 + 0.4 * sin(time * 4)));
        c.paint(Label(text("SHIFT RUN  T TIME"), 22).moved(float2(60, 0)).filled(p), colours.white.withAlpha(0.6));
        c.paint(Label(text("M MENU"), 22).moved(float2(280, 0)).filled(p), colours.white.withAlpha(0.6));
        return c;
    }
    float hour = sky.sunWay.w;
    uint h = uint(hour), m = uint(frac(hour) * 60);
    Text clock = text("").appended(h).appended(m < 10 ? text(":0") : text(":")).appended(m);
    bool night = sky.lightWay.w > 0.5;
    c.paint(Circle(9).moved(float2(-226, 0)).filled(p, 1), night ? colour(0.75, 0.8, 0.95, 0.9) : colours.gold);
    c.paint(Label(clock, 24).moved(float2(-150, 0)).filled(p), colours.white);
    uint place = nearestPlace();
    Text name = place == Sites + 1 ? text("THE FALLS") : place < Sites ? placeName(place) : text("THE WILDS");
    c.paint(Label(name, 22).moved(float2(80, 0)).filled(p), colour(0.86, 0.8, 0.62, 1));
    return c;
}

void graph()
{
    bakeLand();
    planWorld();
    bakeGround();
    plantTrees();
    growForms();
    plantRocks();
    buildHouses();
    buildLandmarks();
    buildBridges();
    buildPosts();
    fillGrid();
    findWater();
    play();
    weather();
    lightUp();
    clearCasters();
    gatherCasters();
    pickShadowLights();
    buildBall();
    clusters.cleared();
    boulders.emptied();
    boulders.listed(world, clusters);
    stacks.emptied();
    stacks.listed(world, clusters);
    bridgeArches.emptied();
    bridgeArches.listed(world, clusters);
    windmillSails.emptied();
    windmillSails.listed(world, clusters);
    banners.emptied();
    banners.listed(world, clusters);
    flocks.emptied();
    flocks.listed(world, clusters);
    spires.emptied();
    spires.listed(world, clusters);
    yardFences.emptied();
    yardFences.listed(world, clusters);
    houseRoofs.emptied();
    houseRoofs.listed(world, clusters);
    lampBulbs.emptied();
    lampBulbs.listed(world, clusters);
    builtSolids.emptied();
    builtSolids.listed(world, clusters);
    mobParts.emptied();
    mobParts.listed(world, clusters);
    shotBolts.emptied();
    shotBolts.listed(world, clusters);
    forestTrees.emptied();
    forestTrees.listed(world, clusters);
    grassClumps.emptied();
    grassClumps.listed(world, clusters);
    terrainPatches.emptied();
    terrainPatches.listed(world, clusters);
    terrainDrawn(visDepth, visIds, depth: gDepth);
    grassDrawn(visDepth, visIds, depth: gDepth);
    boulderDrawn(visDepth, visIds, depth: gDepth);
    stackDrawn(visDepth, visIds, depth: gDepth);
    archDrawn(visDepth, visIds, depth: gDepth);
    sailDrawn(visDepth, visIds, depth: gDepth);
    flagDrawn(visDepth, visIds, depth: gDepth);
    birdDrawn(visDepth, visIds, depth: gDepth);
    spireDrawn(visDepth, visIds, depth: gDepth);
    fenceDrawn(visDepth, visIds, depth: gDepth);
    roofDrawn(visDepth, visIds, depth: gDepth);
    bulbDrawn(visDepth, visIds, depth: gDepth);
    solidDrawn(visDepth, visIds, depth: gDepth);
    creatureDrawn(visDepth, visIds, depth: gDepth);
    shotDrawn(visDepth, visIds, depth: gDepth);
    treeDrawn(visDepth, visIds, depth: gDepth);
    tiles.unclassified();
    classified();
    tiles.queued(work);
    work.run(rocky, straw, bridgeStone, sailCloth, flagCloth, feather, slateSpire, timberFence, roofTile, lampGlow, masonryLook, creatureMat, shotGlow, treeFoliage, grassMat, soilMat);
    river(gAlbedo, gNormal, gWorld, depth: gDepth);
    sunVolume(gDepth);
    markSunShadow(sunShadow, depth: gDepth);
    lightTiles();
    for (int s = 0; s < ShadowLights; s++)
    {
        pointVolume(gDepth, s);
        shadeShadowLight(lit, depth: gDepth, s);
    }
    computeAo();
    aoBlurX();
    aoBlurY();
    shadeLand();
    compose();
    smoke(hdr, depth: gDepth);
    glowDown();
    glowBlurX();
    glowBlurY();
    wideDown();
    wideBlurX();
    wideBlurY();
    finish();
    present(shown);
    hud(frame);
    menuDraw(frame);
}
