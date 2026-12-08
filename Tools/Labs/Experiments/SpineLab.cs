using System;
using MoonWorks.Graphics;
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
        "Doll 1: spawns bg + shared FrostedGlass material + panel (MaterialRef).",
        "Epoch 0: opaque procedural neon grid.",
        "Wall #1: hardware blit + 7-level backdrop mip pyramid.",
        "Epoch 1: FrostedGlass panel sampling backdrop.sampleLod via set-4 bindless.",
    ];

    public IToolStage CreateStage(LabContext context, Handle parent, Rect2 area) => new Stage(context, parent, area);

    private sealed class Stage : IToolStage
    {
        private const string SceneXs = """
            component NeonBackdrop {
                float scale;
                float speed;
            }

            component FrostedGlass {
                float blurLod;
                float4 tint;
                float cornerRadius;
            }

            system setup_scene once
            {
                if (frameIndex > 0u)
                    return;

                let bg = spawn;
                add NeonBackdrop(scale: 12.0, speed: 1.5) to bg;
                add Target(FinalFrame) to bg;

                let glassMat = spawn;
                add FrostedGlass(blurLod: 3.5, tint: float4(0.08, 0.14, 0.28, 0.35), cornerRadius: 36.0) to glassMat;
                // Material entity itself does not draw to FinalFrame
                _spineWorld()->targets[glassMat.id] = 255u;

                let panel = spawn;
                add Target(FinalFrame) to panel;
                add MaterialRef(glassMat) to panel;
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
            """;

        private readonly LabContext _context;
        private readonly SpineHost _spine;
        private readonly Texture _target;
        private readonly Handle _texHandle;
        private readonly Handle _item;
        private long _frame;
        private float _time;
        private float _dt;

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
