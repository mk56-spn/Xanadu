using System.Collections.Generic;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Gpu;

/// <summary>Which stage a values block goes to.</summary>
internal enum ParamsStage { Fragment, Vertex, Compute }

/// <summary>An effect's values packed into uniform buffer 1: its defaults, then the material's, then the item's own.</summary>
internal static class ShaderParams
{
    /// <summary>Resolves an <c>[Asset("path")]</c> uniform to its global bindless sampled-image slot (set by <see cref="HostTextures"/>).</summary>
    public static Func<string, uint>? ResolveAsset { get; set; }

    public static unsafe void Push(CommandBuffer commands, CompiledShader compiled, CanvasMaterial? material,
        IReadOnlyDictionary<string, Vector4>? instance, ParamsStage stage = ParamsStage.Fragment)
    {
        Span<byte> bytes = stackalloc byte[compiled.ParamsSize];
        Pack(bytes, compiled, material, instance, []);

        fixed (byte* data = bytes)
        {
            switch (stage)
            {
                case ParamsStage.Compute:
                    commands.PushComputeUniformData(data, (uint)bytes.Length, 1);
                    break;
                case ParamsStage.Vertex:
                    commands.PushVertexUniformData(data, (uint)bytes.Length, 1);
                    break;
                default:
                    commands.PushFragmentUniformData(data, (uint)bytes.Length, 1);
                    break;
            }
        }
    }

    /// <summary>
    /// The values block as bytes: each value's default, then the material's, then <paramref name="instance"/>'s; when
    /// <paramref name="own"/> has a value for every one of them (in the block's order), those instead.
    /// </summary>
    public static void Pack(Span<byte> bytes, CompiledShader compiled, CanvasMaterial? material,
        IReadOnlyDictionary<string, Vector4>? instance, ReadOnlySpan<Vector4> own)
    {
        bytes.Clear();
        bool owned = own.Length >= compiled.Params.Length;
        for (int k = 0; k < compiled.Params.Length; k++)
        {
            ShaderParam param = compiled.Params[k];
            if (param.Asset is { } assetPath)
            {
                uint slot = ResolveAsset?.Invoke(assetPath) ?? 0;
                BitConverter.TryWriteBytes(bytes.Slice(param.Offset, 4), slot);
                continue;
            }
            if (param.IsMatrix)
            {
                PackMatrix(bytes, param, material);
                continue;
            }

            // A whole number set exact goes up bit for bit, unless a run sets its own.
            if (!owned && param.IsInt && material?.Integers.TryGetValue(param.Name, out int exact) == true
                && instance?.ContainsKey(param.Name) != true)
            {
                BitConverter.TryWriteBytes(bytes.Slice(param.Offset, 4), exact);
                continue;
            }

            Vector4 value = param.Default;
            if (owned)
                value = own[k];
            else
            {
                if (material?.TryGet(param.Name, out Vector4 set) == true)
                    value = set;
                if (instance?.TryGetValue(param.Name, out Vector4 run) == true)
                    value = run;
            }

            Span<float> floats = [value.X, value.Y, value.Z, value.W];
            for (int i = 0; i < Math.Min(4, param.Size / 4); i++)
                Write(bytes.Slice(param.Offset + i * 4, 4), floats[i], param.IsInt);
        }
    }

    /// <summary>A matrix value, row by row, each row 16 bytes on from the last as Slang lays it out; the identity when the material sets none.</summary>
    private static void PackMatrix(Span<byte> bytes, ShaderParam param, CanvasMaterial? material)
    {
        Matrix4x4 value = material?.Matrices.TryGetValue(param.Name, out Matrix4x4 set) == true ? set : Matrix4x4.Identity;
        int rows = Math.Min(param.Rows, 4), columns = Math.Min(param.Columns, 4);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int at = param.Offset + row * 16 + column * 4;
                if (at + 4 <= bytes.Length)
                    Write(bytes.Slice(at, 4), value[row, column], param.IsInt);
            }
        }
    }

    private static void Write(Span<byte> slot, float value, bool isInt)
    {
        if (isInt)
            BitConverter.TryWriteBytes(slot, (int)MathF.Round(value));
        else
            BitConverter.TryWriteBytes(slot, value);
    }
}
