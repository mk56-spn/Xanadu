module misc.mannequin.platformer;
use engine.input;
use misc.mannequin.data;

// Playable 2.5D side-scrolling platformer simulation (controls, collision, coyote time,
// jump buffering, double jump, drop-through platforms, crouch, kick flourish, and camera tracking).
// Engine coordinates: +x = screen right, -y = UP, +y = DOWN, -z = toward camera.

/// Switch between playable 2D Platformer and Studio Showcase inspection mode.
[Options("2D Platformer|Studio Showcase")]
[Default(0)] uniform uint sceneMode;

public const uint PlatformCount = 12u;
public const uint BgPillarCount = 10u;

/// Persistent GPU platformer state for the mannequin character (one row in platformer_sim.state).
public struct PlatformerState {
    float4 posVel;     // xy = world feet position (x right, y down; 0 = ground), zw = velocity (vx, vy)
    float4 anim;       // x = facing (+1 right, -1 left), y = smoothed root yaw, z = runCycle phase, w = runBlend (0..1)
    float4 timers;     // x = coyoteTimer, y = jumpBuffer, z = landTimer, w = attackTimer
    float4 state;      // x = grounded (0/1), y = jumpsLeft (0..2), z = crouchBlend (0..1), w = airTime
    float4 cam;        // xy = smooth camera target (x, y), z = dropThroughTimer, w = initialized (1.0)
};

/// Returns platform box `(minX, maxX, topY, height)` in world space (y down -> topY <= 0).
/// Platforms 0, 10, 11 are solid ground/walls; 1..9 are one-way elevated gothic stone ledges!
public float4 platformBox(uint idx)
{
    if (idx == 0u)  return float4(-16.0, 26.0,  0.00, 3.20); // Main cobblestone courtyard floor
    if (idx == 1u)  return float4( -5.8, -2.4, -1.25, 0.34); // Left low stepping ledge
    if (idx == 2u)  return float4(-10.8, -6.4, -2.45, 0.38); // Left high gothic balcony
    if (idx == 3u)  return float4(  2.4,  5.6, -1.20, 0.34); // Entry step right
    if (idx == 4u)  return float4(  6.5, 10.4, -2.35, 0.38); // Mid floating stone bridge
    if (idx == 5u)  return float4(  1.8,  5.2, -3.45, 0.36); // Upper spire overlook
    if (idx == 6u)  return float4( 11.4, 14.4, -1.50, 0.34); // Lower twin-hop stone
    if (idx == 7u)  return float4( 15.0, 20.0, -2.70, 0.40); // High gothic viaduct right
    if (idx == 8u)  return float4( 11.2, 14.5, -3.75, 0.36); // Crowned high platform
    if (idx == 9u)  return float4( 20.8, 25.0, -1.35, 0.36); // Far courtyard terrace
    if (idx == 10u) return float4(-16.8,-15.6, -6.50, 9.70); // Left stone boundary wall
    return float4(25.6, 26.8, -6.50, 9.70);                  // Right stone boundary wall
}

/// Platform half-depth along Z (front/back thickness of the 3D stone slab).
public float platformHalfDepth(uint idx)
{
    if (idx == 0u) return 2.40;
    if (idx >= 10u) return 1.80;
    return 0.82;
}

/// True for one-way elevated ledges that the player can jump up through and drop down through.
public bool platformOneWay(uint idx)
{
    return idx >= 1u && idx <= 9u;
}

/// Returns background gothic pillar position `(x, baseY, z, height)`.
public float4 bgPillarInfo(uint idx)
{
    float x = -13.5 + float(idx) * 4.3;
    float z = 2.65 + (float(idx & 1u) * 0.55);
    float h = 7.4 + (float((idx + 1u) % 3u) * 0.65);
    return float4(x, 0.20, z, h);
}

/// Advances 2D platformer physics, controls, collisions, animation timers, and follow camera.
system platformer_sim
    after input_ingest
    once
{
    list PlatformerState state[1];

    PlatformerState s = state[0];
    if (s.cam.w < 0.5) {
        s.posVel = float4(0.0, 0.0, 0.0, 0.0);
        s.anim   = float4(1.0, -0.32, 0.0, 0.0);
        s.timers = float4(0.12, 0.0, 0.0, 0.0);
        s.state  = float4(1.0, 2.0, 0.0, 0.0);
        s.cam    = float4(0.8, -1.55, 0.0, 1.0);
    }

    if (sceneMode != 0u) {
        state[0] = s;
        return;
    }

    float hdt = clamp(dt, 0.001, 0.04);

    // Read keyboard + gamepad inputs from engine.input
    float moveX = 0.0;
    bool sprint = false;
    bool jumpPressed = false;
    bool jumpHeld = false;
    bool downHeld = false;
    bool attackPressed = false;

    uint inp = input_ingest.state[0];
    if (inp != 0u) {
        if (has<KeyBits>(inp - 1u)) {
            KeyBits k = get<KeyBits>(inp - 1u);
            moveX += (keyHeld(k, KeyD) || keyHeld(k, KeyRight)) ? 1.0 : 0.0;
            moveX -= (keyHeld(k, KeyA) || keyHeld(k, KeyLeft))  ? 1.0 : 0.0;
            sprint = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
            jumpPressed = keyPressed(k, KeySpace) || keyPressed(k, KeyW) || keyPressed(k, KeyUp);
            jumpHeld    = keyHeld(k, KeySpace)    || keyHeld(k, KeyW)    || keyHeld(k, KeyUp);
            downHeld    = keyHeld(k, KeyS)        || keyHeld(k, KeyDown);
            attackPressed = keyPressed(k, KeyJ) || keyPressed(k, KeyK) || keyPressed(k, KeyZ) || keyPressed(k, KeyX);
        }
        if (has<Gamepad>(inp - 1u)) {
            Gamepad g = get<Gamepad>(inp - 1u);
            if (g.plugged != 0u) {
                float sx = g.sticks.x;
                if (abs(sx) > 0.20) moveX = clamp(moveX + sx, -1.0, 1.0);
                if (padHeld(g, PadRight)) moveX = 1.0;
                if (padHeld(g, PadLeft))  moveX = -1.0;
                if (padHeld(g, PadDown) || g.sticks.y > 0.55) downHeld = true;
                if (padPressed(g, PadSouth)) jumpPressed = true;
                if (padHeld(g, PadSouth))    jumpHeld = true;
                if (padHeld(g, PadRightShoulder) || g.triggers.y > 0.4) sprint = true;
                if (padPressed(g, PadWest) || padPressed(g, PadEast)) attackPressed = true;
            }
        }
    }
    moveX = clamp(moveX, -1.0, 1.0);

    float2 pos = s.posVel.xy;
    float2 vel = s.posVel.zw;
    float facing = s.anim.x >= 0.0 ? 1.0 : -1.0;
    float yawSmooth = s.anim.y;
    float runCycle = s.anim.z;
    float runBlend = s.anim.w;

    float coyote = max(s.timers.x - hdt, 0.0);
    float jBuf   = max(s.timers.y - hdt, 0.0);
    float landT  = max(s.timers.z - hdt, 0.0);
    float atkT   = max(s.timers.w - hdt, 0.0);

    bool grounded = s.state.x > 0.5;
    float jumpsLeft = s.state.y;
    float crouchBlend = s.state.z;
    float airTime = s.state.w;
    float dropTimer = max(s.cam.z - hdt, 0.0);

    if (grounded) {
        coyote = 0.11;
        jumpsLeft = 2.0;
    }

    // Crouch vs drop-through elevated platforms
    bool crouching = grounded && downHeld && abs(moveX) < 0.25 && atkT <= 0.0;
    crouchBlend = lerp(crouchBlend, crouching ? 1.0 : 0.0, 1.0 - exp(-hdt * 18.0));

    if (jumpPressed) {
        if (grounded && downHeld && pos.y < -0.20) {
            // Drop cleanly down through elevated one-way platform
            dropTimer = 0.22;
            grounded = false;
            coyote = 0.0;
            pos.y += 0.05;
            vel.y = 1.4;
        } else {
            jBuf = 0.13;
        }
    }

    if (attackPressed && atkT <= 0.05) {
        atkT = 0.36;
    }

    // Horizontal acceleration & crisp deceleration (Bloodstained/Castlevania responsive feel!)
    float maxSpeed = sprint ? 6.6 : 4.7;
    if (crouching) maxSpeed = 0.0;
    float targetVx = moveX * maxSpeed;
    float accel = grounded ? (abs(moveX) > 0.05 ? 36.0 : 32.0) : (abs(moveX) > 0.05 ? 24.0 : 9.0);
    if (vel.x < targetVx) vel.x = min(vel.x + accel * hdt, targetVx);
    else                  vel.x = max(vel.x - accel * hdt, targetVx);

    if (abs(moveX) > 0.08)
        facing = moveX > 0.0 ? 1.0 : -1.0;

    // Idle faces forward-ish 3/4 toward camera (-0.32/+0.32); running, jumping, or kicking turns briskly side-on (-1.26/+1.26)!
    bool activeMove = !grounded || abs(moveX) > 0.08 || abs(vel.x) > 0.45 || atkT > 0.0 || crouching;
    float sideYaw = facing > 0.0 ? -1.26 : 1.26;
    float idleYaw = facing > 0.0 ? -0.32 : 0.32;
    float targetYaw = activeMove ? sideYaw : idleYaw;
    float turnRate = activeMove ? 18.0 : 8.5;
    yawSmooth = lerp(yawSmooth, targetYaw, 1.0 - exp(-hdt * turnRate));

    // Jump execution (ground/coyote jump + crisp double jump!)
    if (jBuf > 0.0) {
        if (coyote > 0.0) {
            vel.y = -7.65;
            grounded = false;
            coyote = 0.0;
            jBuf = 0.0;
            jumpsLeft = 1.0;
            landT = 0.0;
            airTime = 0.0;
        } else if (jumpsLeft > 0.5) {
            vel.y = -6.95;
            jBuf = 0.0;
            jumpsLeft = 0.0;
            airTime = 0.0;
        }
    }

    // Variable jump height: releasing jump early trims upward momentum cleanly
    if (!jumpHeld && vel.y < -2.4) {
        vel.y += 28.0 * hdt;
    }

    // Gravity (snappier falling than rising for crisp platformer feel!)
    float grav = vel.y > 0.0 ? 24.5 : 19.5;
    vel.y = min(vel.y + grav * hdt, 14.5);

    // Integrate position and resolve collisions against platforms & boundary walls
    float prevY = pos.y;
    pos.x += vel.x * hdt;
    pos.x = clamp(pos.x, -15.1, 25.1);

    pos.y += vel.y * hdt;

    bool wasGrounded = grounded;
    grounded = false;
    float halfFootW = 0.24;

    if (vel.y >= 0.0) {
        for (uint p = 0u; p < PlatformCount; p++) {
            float4 b = platformBox(p);
            if (p >= 10u) continue; // side walls handled by clamp above
            bool oneWay = platformOneWay(p);
            if (oneWay && dropTimer > 0.0) continue;
            if (pos.x + halfFootW >= b.x && pos.x - halfFootW <= b.y) {
                float topY = b.z;
                // Land if feet crossed topY this step (or stayed snapped within 0.08m while walking)
                float tol = wasGrounded ? 0.12 : 0.04;
                if (prevY <= topY + tol && pos.y >= topY) {
                    pos.y = topY;
                    if (!wasGrounded && vel.y > 2.2) {
                        landT = clamp(vel.y * 0.020, 0.10, 0.20);
                    }
                    vel.y = 0.0;
                    grounded = true;
                    break;
                }
            }
        }
    }

    // Fallback safety floor
    if (pos.y > 0.0) {
        pos.y = 0.0;
        vel.y = 0.0;
        grounded = true;
    }

    // Locomotion animation phase & blend
    float speed = abs(vel.x);
    if (grounded) {
        airTime = 0.0;
        float targetBlend = saturate(speed / 3.4);
        runBlend = lerp(runBlend, targetBlend, 1.0 - exp(-hdt * 16.0));
        runCycle += speed * hdt * 2.65;
    } else {
        airTime += hdt;
        runBlend = lerp(runBlend, 0.0, 1.0 - exp(-hdt * 10.0));
    }

    // Smooth side-scrolling 2.5D follow camera with horizontal look-ahead!
    float camTargetX = clamp(pos.x + facing * (0.75 + speed * 0.14), -9.0, 19.0);
    float camTargetY = min(pos.y - 1.55, -1.45);
    float2 camXY = s.cam.xy;
    camXY.x = lerp(camXY.x, camTargetX, 1.0 - exp(-hdt * 6.5));
    camXY.y = lerp(camXY.y, camTargetY, 1.0 - exp(-hdt * 5.2));

    s.posVel = float4(pos, vel);
    s.anim   = float4(facing, yawSmooth, runCycle, runBlend);
    s.timers = float4(coyote, jBuf, landT, atkT);
    s.state  = float4(grounded ? 1.0 : 0.0, jumpsLeft, crouchBlend, airTime);
    s.cam    = float4(camXY, dropTimer, 1.0);
    state[0] = s;
}
