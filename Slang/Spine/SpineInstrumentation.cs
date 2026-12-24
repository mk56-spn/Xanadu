using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>Pixel map mode for <see cref="SpineInstrumentation"/>.</summary>
public enum SpineMapKind { None, Cost, Value }

/// <summary>
/// Typed IDE instrumentation for Spine programs: per-pixel <see cref="SpineMapKind.Cost"/>
/// (GPU cycle clock on log2 inferno) and <see cref="SpineMapKind.Value"/> (what one line sets, on viridis or RGB),
/// backed by the cross-frame atomic range outbox (<see cref="FrameRanges.List"/>). Zero regex text surgery.
/// </summary>
public sealed record SpineInstrumentation(SpineMapKind Kind, string? FragmentSystem = null)
{
    public static SpineInstrumentation Cost(string? fragmentSystem = null) =>
        new(SpineMapKind.Cost, fragmentSystem);

    /// <summary>What the source gives to <see cref="Set"/> (<see cref="ValueMap.Held"/>), in a look or in any function it calls.</summary>
    public static SpineInstrumentation Value(string? fragmentSystem = null) =>
        new(SpineMapKind.Value, fragmentSystem);

    /// <summary>The function a value map's source gives its value to.</summary>
    public const string Set = "_spineValSet";

    public bool Active => Kind != SpineMapKind.None;

    public bool AppliesTo(string fragmentName) =>
        Active && (string.IsNullOrEmpty(FragmentSystem) || string.Equals(FragmentSystem, fragmentName, StringComparison.Ordinal));

    /// <summary>Adds the range outbox and its once-a-frame roll system to <paramref name="ir"/> when active.</summary>
    public static SpineIr Prepare(SpineIr ir, SpineInstrumentation? inst)
    {
        if (inst is not { Active: true })
            return ir;

        List<SpineOutbox> outboxes = [.. ir.Outboxes];
        if (!outboxes.Any(o => o.Name == FrameRanges.List))
            outboxes.Add(new SpineOutbox(FrameRanges.List, "uint", (FrameRanges.Slots * FrameRanges.Words).ToString(), false));

        List<SpineDoll1System> doll1 = [.. ir.Doll1Systems];
        const string rollName = "xanaduRangesRoll";
        if (!doll1.Any(s => s.Name == rollName))
        {
            string body = $$"""
                for (uint k = 0u; k < {{FrameRanges.Slots}}u; k++)
                {
                    uint at = k * {{FrameRanges.Words}}u;
                    {{FrameRanges.List}}[at + 2u] = {{FrameRanges.List}}[at];
                    {{FrameRanges.List}}[at + 3u] = {{FrameRanges.List}}[at + 1u];
                    {{FrameRanges.List}}[at] = 0xFFFFFFFFu;
                    {{FrameRanges.List}}[at + 1u] = 0u;
                }
                """;
            doll1.Add(new SpineDoll1System(rollName, IsPublic: false, new OnceDomain(), [], null, body, [], [], 0, "spine-instrumentation"));
        }

        return ir with { Outboxes = outboxes, Doll1Systems = doll1 };
    }

    /// <summary>Emits the GPU range, cycle clock, and heatmap helpers into the shared Spine header.</summary>
    public static string Header(SpineInstrumentation? inst)
    {
        if (inst is not { Active: true })
            return "";

        var sb = new StringBuilder(2048);
        sb.AppendLine($$"""
            // ---- Spine instrumentation ({{inst.Kind}}) ----
            uint _spineRangeKey(float v) { uint u = asuint(v); return (u & 0x80000000u) != 0u ? ~u : (u | 0x80000000u); }
            float _spineRangeValue(uint k) { return asfloat((k & 0x80000000u) != 0u ? (k & 0x7FFFFFFFu) : ~k); }
            void _spineRangeAdd(uint slot, float v)
            {
                if (isnan(v) || isinf(v)) return;
                uint* r = _spineOutbox_{{FrameRanges.List}}();
                uint before;
                InterlockedMin(r[slot * {{FrameRanges.Words}}u], _spineRangeKey(v), before);
                InterlockedMax(r[slot * {{FrameRanges.Words}}u + 1u], _spineRangeKey(v), before);
            }
            float2 _spineRange(uint slot)
            {
                uint* r = _spineOutbox_{{FrameRanges.List}}();
                uint low = r[slot * {{FrameRanges.Words}}u + 2u], high = r[slot * {{FrameRanges.Words}}u + 3u];
                return high == 0u ? float2(0.0, 1.0) : float2(_spineRangeValue(low), _spineRangeValue(high));
            }
            """);

        if (inst.Kind == SpineMapKind.Cost)
        {
            sb.AppendLine($$"""
                uint _spineCycleCount()
                {
                    uint2 now = spirv_asm
                    {
                        OpCapability ShaderClockKHR;
                        OpExtension "SPV_KHR_shader_clock";
                        result:$$uint2 = OpReadClockKHR $(uint(3));
                    };
                    return now.x;
                }
                float4 _spineCostPaint(uint began, float4 col)
                {
                    float spent = float(_spineCycleCount() - began);
                    float kept = (col.r + col.g + col.b + col.a) * 1e-30;
                    _spineRangeAdd({{CostMap.Slot}}u, spent);
                    float2 span = log2(max(_spineRange({{CostMap.Slot}}u), float2(1.0)));
                    float t = (log2(max(spent, 1.0)) - span.x) / max(span.y - span.x, 1e-6);
                    return float4({{PixelPaint.Inferno("t")}} + kept, 1.0);
                }
                """);
        }
        else if (inst.Kind == SpineMapKind.Value)
        {
            sb.AppendLine($$"""
                static float4 _spineValHeld = float4(0.0);
                static uint _spineValWidth = 0u;
                static bool _spineValHere = false;
                void _spineValHold(float4 v, uint w)
                {
                    _spineValHeld = v; _spineValWidth = w; _spineValHere = true;
                    for (uint k = 0u; k < w; k++)
                        _spineRangeAdd({{ValueMap.Slot}}u, v[k]);
                }
                __generic<T> void {{Set}}(T v) { }
                """);
            foreach (string scalar in (string[])["float", "half", "int", "uint", "bool"])
            {
                for (int width = 1; width <= 4; width++)
                {
                    string type = width == 1 ? scalar : $"{scalar}{width}";
                    string widened = width == 1 ? "float(v)" : $"float{width}(v)";
                    string padded = width == 4 ? widened : $"float4({widened}{string.Concat(Enumerable.Repeat(", 0.0", 4 - width))})";
                    sb.AppendLine($"void {Set}({type} v) {{ _spineValHold({padded}, {width}u); }}");
                }
            }
            sb.AppendLine($$"""
                float4 _spineValPaint(float4 col)
                {
                    float4 v = _spineValHeld;
                    uint w = _spineValWidth;
                    float kept = (col.r + col.g + col.b + col.a) * 1e-30;
                    if (!_spineValHere) return float4(0.15, 0.15, 0.18, 1.0) + kept;
                    for (uint k = 0u; k < w; k++)
                        if (isnan(v[k]) || isinf(v[k]))
                            return float4({{UndefinedChecks.Paint}} + kept, 1.0);
                    float2 span = _spineRange({{ValueMap.Slot}}u);
                    float4 t = saturate((v - span.x) / max(span.y - span.x, 1e-20));
                    if (w == 1u)
                        return float4({{PixelPaint.Viridis("t.x")}} + kept, 1.0);
                    return float4(t.x + kept, t.y, w > 2u ? t.z : 0.0, 1.0);
                }
                """);
        }

        return sb.ToString();
    }
}
