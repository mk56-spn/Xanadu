using System;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Host.Tools;
using Xanadu.Rendering.Spine;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Labs.Experiments;

/// <summary>
/// Live GPU verification of the 3-Doll Matryoshka Spine (Docs/xslang/spine.md):
/// Doll 1 spawns a background entity + shared FrostedGlass Material entity + foreground panel via MaterialRef.
/// SpineDrawPrep splits Pass Epoch 0 (vivid grid) -> Backdrop Mip Pyramid -> Pass Epoch 1 (FrostedGlass sampling backdrop.sampleLod).
/// </summary>
internal sealed class SpineLab : ILabExperiment
{
    public string Name => "SPINE";

    public string[] Notes =>
    [
        "3-Doll Matryoshka Spine live GPU proof.",
        "Doll 1: spawns bg + offscreen Badge surface + FrostedGlass + 3D meshlet HoloCard.",
        "Offscreen DAG: BadgeEmblem renders into pooled 256x256 Surface.",
        "Epoch 0: opaque neon grid + Wall #1 7-level backdrop mip pyramid.",
        "Epoch 1: FrostedGlass (backdrop.sampleLod) + Meshlet HoloCard (sampleSurface).",
    ];

    public IToolStage CreateStage(LabContext context, Handle parent, Rect2 area) => new Stage(context, parent, area);

    private sealed class Stage : IToolStage
    {
        private static readonly OutboxId<Vector4> StatsOutbox = new("SpineStats");

        private const string SceneXs = """
            pool Surface BadgeSurfaces[1] { format: rgba16f, size: (256, 256) };
            outbox float4 SpineStats[1];

            component NeonBackdrop {
                float scale;
                float speed;
            }

            component FrostedGlass {
                float blurLod;
                float4 tint;
                float cornerRadius;
            }

            component BadgeEmblem {
                float pulse;
            }

            component HoloCard {
                Entity surface;
                float tilt;
            }

            system setup_scene once
            {
                if (frameIndex > 0u)
                    return;

                let bg = spawn;
                add NeonBackdrop(scale: 12.0, speed: 1.5) to bg;
                add Target(FinalFrame) to bg;

                let badgeSurf = BadgeSurfaces.claim();
                let badge = spawn;
                add BadgeEmblem(pulse: 2.0) to badge;
                add Target(badgeSurf) to badge;

                let glassMat = spawn;
                add FrostedGlass(blurLod: 3.5, tint: float4(0.08, 0.14, 0.28, 0.35), cornerRadius: 36.0) to glassMat;
                _spineWorld()->targets[glassMat.id] = 255u;

                let panel = spawn;
                add Target(FinalFrame) to panel;
                add MaterialRef(glassMat) to panel;

                let card = spawn;
                add HoloCard(surface: badgeSurf, tilt: 0.14) to card;
                add Target(FinalFrame) to card;
                add Reads(badgeSurf) to card;
                add DrawOrder(20u) to card;
            }

            system record_stats once
            {
                SpineStats[0] = float4(float(frameIndex), time, float(_spineWorld()->aliveCount), 1.0);
            }

            [Opaque]
            system badge_emblem
                each fragment px of entity e (in BadgeEmblem b)
            {
                float2 d = px.uv - float2(0.5, 0.5);
                float r = length(d);
                float ring = smoothstep(0.46, 0.40, r) - smoothstep(0.32, 0.27, r);
                float core = smoothstep(0.22, 0.06, r);
                float rays = 0.5 + 0.5 * sin(atan2(d.y, d.x) * 8.0 + time * b.pulse);
                float3 gold = float3(1.0, 0.78, 0.18);
                float3 amber = float3(0.98, 0.36, 0.12);
                float3 bg = float3(0.06, 0.05, 0.12);
                float3 col = lerp(bg, lerp(amber, gold, rays), saturate(ring + core));
                merge float4(col, 1.0) into e.target;
            }

            [Opaque]
            system neon_backdrop
                each fragment px of entity e (in NeonBackdrop b)
            {
                float2 uv = px.uv;
                float2 p = uv * b.scale;
                float stripe = 0.5 + 0.5 * sin((p.x + p.y) * 3.14159 + time * b.speed);
                float ring = smoothstep(0.32, 0.28, length(uv - float2(0.5, 0.5)));
                float3 c1 = float3(0.04, 0.08, 0.18);
                float3 c2 = float3(0.05, 0.78, 0.95);
                float3 c3 = float3(0.95, 0.22, 0.58);
                float3 col = lerp(c1, c2, stripe * 0.65);
                col = lerp(col, c3, ring);
                merge float4(col, 1.0) into e.target;
            }

            system frosted_glass
                each fragment px of entity e (in FrostedGlass g)
                reads backdrop
            {
                float2 halfSize = px.rectSize * float2(0.28, 0.26);
                float2 rel = px.local - px.rectSize * 0.5;
                float2 q = abs(rel) - (halfSize - float2(g.cornerRadius, g.cornerRadius));
                float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - g.cornerRadius;
                if (d > 1.5)
                    discard;

                float mask = saturate(0.5 - d);
                float border = saturate(1.0 - abs(d) * 0.6) * 0.55;
                float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
                float3 tinted = lerp(behind, g.tint.rgb, g.tint.a) + float3(0.7, 0.9, 1.0) * border;
                merge float4(tinted, mask) into e.target with blend mix;
            }

            system holo_card_mesh
                each meshlet m (4 corners, 2 triangles) of entity e (in HoloCard c)
            {
                m.setCounts(4u, 2u);
                if (_tid.x == 0u)
                {
                    float t = c.tilt;
                    m.setCorner(0u, float4( 0.42,  0.76 - t, 0.0, 1.0), float2(0.0, 0.0));
                    m.setCorner(1u, float4( 0.88,  0.86,     0.0, 1.0), float2(1.0, 0.0));
                    m.setCorner(2u, float4( 0.88,  0.22,     0.0, 1.0), float2(1.0, 1.0));
                    m.setCorner(3u, float4( 0.42,  0.32 + t, 0.0, 1.0), float2(0.0, 1.0));
                    m.setTriangle(0u, 0u, 1u, 2u);
                    m.setTriangle(1u, 0u, 2u, 3u);
                }
                raster m;
            }

            system holo_card_frag
                each fragment px of entity e (in HoloCard c)
                reads backdrop
            {
                float4 badge = sampleSurface(c.surface, px.uv);
                float edge = max(abs(px.uv.x - 0.5), abs(px.uv.y - 0.5));
                float rim = smoothstep(0.45, 0.49, edge);
                float3 col = badge.rgb + float3(0.4, 0.85, 1.0) * rim * 0.7;
                merge float4(col, 0.95) into e.target with blend mix;
            }
            """;

        private readonly LabContext _context;
        private readonly SpineHost _spine;
        private readonly Texture _target;
        private readonly Handle _texHandle;
        private readonly Handle _item;
        private long _frame;
        private float _time;
        private float _dt;
        private bool _loggedStats;

        public Stage(LabContext context, Handle parent, Rect2 area)
        {
            _context = context;
            _spine = new SpineHost(context.Device);
            SpinePlan plan = SpineBackend.Compile([("spine_lab.xs", SceneXs)]);
            _spine.Load(plan);

            uint w = (uint)Math.Max(64, (int)area.Size.X);
            uint h = (uint)Math.Max(64, (int)area.Size.Y);
            _target = Texture.Create2D(context.Device, "spine_lab_target", w, h, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            _texHandle = context.Show(_target);

            ICanvasServer canvas = CanvasServer.Current;
            _item = canvas.CreateItem();
            canvas.SetParent(_item, parent);
            canvas.AddTextureRect(_item, new Rect2(area.Position, area.Size), _texHandle);
        }

        public void Update(in ToolFrame frame)
        {
            _time = frame.Time;
            _dt = frame.Delta;
            if (!_loggedStats)
            {
                ReadOnlySpan<Vector4> stats = _spine.Bridge.ReadOutbox(StatsOutbox);
                if (stats.Length > 0 && stats[0].W > 0.5f)
                {
                    _loggedStats = true;
                    Console.WriteLine($"SpineOutbox readback: frame={stats[0].X:F0}, time={stats[0].Y:F3}s, aliveEntities={stats[0].Z:F0}");
                }
            }
        }

        public void Render(CommandBuffer commands)
        {
            _spine.RunFrame(commands, _target, _frame, Math.Max(0, _frame - 4), _time, _dt);
            _frame++;
        }

        public void Dispose()
        {
            CanvasServer.Current.Free(_item);
            _context.Hide(_texHandle);
            _spine.Dispose();
            _target.Dispose();
        }
    }
}
