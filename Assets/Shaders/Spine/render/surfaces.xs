module render.surfaces;

// Every surface the frame draws, in the order CryEngine 2 drew them (Mittring, "Finding Next Gen", 2007): the z-pass
// first (each pixel's depth and normal, what every screen-space pass reads), the passes that read it (AO, shafts), the
// sun's shadow cascades and the cube round the eye, then the light, the sky behind it, how bright it all is; the
// composite takes them onto FinalFrame (edges blurred, shafts added, exposed, tonemapped).

/// The z-pass: x = depth along the eye's view (0: nothing drawn), yzw = the normal turned to the eye.
pool Surface frameGeom[1] { format: rgba32f, size: screen, depthStencil: true, life: one_frame };
/// Screen-space ambient occlusion: r = how much sky shows (1 all).
pool Surface frameAo[1] { format: rgba16f, size: screen, life: one_frame, after: frameGeom };
/// Light through the air towards the sun (shafts), a quarter of the screen each way, added in the composite.
pool Surface frameShafts[1] { format: rgba16f, size: (480, 270), life: one_frame, after: frameGeom };
/// The sun's shadow cascades: r = depth from the sun, nearest first.
pool Surface sunShadow[4] { format: r32f, size: (2048, 2048), depthStencil: true, life: one_frame };
/// The world round the eye, a face each (+x, -x, +y, -y, +z, -z): rgb = light, a = 1 where something was drawn.
pool Surface envCube[6] { format: rgba16f, size: (256, 256), depthStencil: true, life: one_frame };
/// The light: linear, unbounded; a = 1 where something was drawn.
pool Surface frameLight[1] { format: rgba16f, size: screen, depthStencil: true, life: one_frame, after: frameAo sunShadow envCube };
/// The light with the sky (and its fog) filled in behind: what the composite and the eye see.
pool Surface frameScene[1] { format: rgba16f, size: screen, life: one_frame, after: frameLight };
/// The scene's brightness (r = log2 of luminance), small, kept across frames for the eye to adapt to.
pool Surface frameBright[1] { format: rgba16f, size: (64, 36), life: multi_frame, after: frameScene };

/// Where a scene's light is drawn.
public Entity frameTarget() { return frameLight.claim(); }
