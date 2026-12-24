using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// The names code has without declaring or importing them, for their colour and to tell a mistake from one of them:
/// Slang's own functions and types, and what the Spine gives every frame list (Docs/xslang/frame-lists.md §5; SpineAbi,
/// SpineIndexHeader and SpineBodyLowerer declare them).
/// </summary>
public static class SlangBuiltIns
{
    /// <summary>Slang's own functions.</summary>
    internal static readonly IReadOnlyList<string> Functions =
    [
        // Slang's: numbers
        "abs", "acos", "acosh", "all", "any", "asin", "asinh", "atan", "atan2", "atanh", "ceil", "clamp", "copysign", "cos", "cosh",
        "cross", "degrees", "determinant", "distance", "dot", "exp", "exp10", "exp2", "faceforward", "floor", "fma", "fmod", "frac",
        "fract", "frexp", "inverse", "isfinite", "isinf", "isnan", "ldexp", "length", "lerp", "lit", "log", "log10", "log2", "mad",
        "max", "max3", "min", "min3", "median3", "modf", "msad4", "mul", "mul24", "mad24", "normalize", "pow", "powr", "radians", "rcp",
        "reflect", "refract", "round", "rsqrt", "saturate", "select", "sign", "sin", "sincos", "sinh", "sinpi", "cospi", "smoothstep",
        "sqrt", "step", "tan", "tanh", "transpose", "trunc", "and", "or",
        // Slang's: bits
        "asdouble", "asfloat", "asfloat16", "asint", "asuint", "asuint16", "asint16", "bit_cast", "reinterpret", "bitfieldExtract",
        "bitfieldInsert", "countbits", "f16tof32", "f32tof16", "firstbithigh", "firstbitlow", "reversebits",
        "packHalf2x16", "packSnorm2x16", "packSnorm4x8", "packUnorm2x16", "packUnorm4x8",
        "unpackHalf2x16", "unpackSnorm2x16", "unpackSnorm4x8", "unpackUnorm2x16", "unpackUnorm4x8",
        // Slang's: pixels
        "clip", "ddx", "ddx_coarse", "ddx_fine", "ddy", "ddy_coarse", "ddy_fine", "fwidth", "fwidth_coarse", "fwidth_fine",
        "EvaluateAttributeAtCentroid", "EvaluateAttributeAtSample", "EvaluateAttributeSnapped", "GetAttributeAtVertex",
        // Slang's: threads
        "AllMemoryBarrier", "AllMemoryBarrierWithGroupSync", "DeviceMemoryBarrier", "DeviceMemoryBarrierWithGroupSync",
        "GroupMemoryBarrier", "GroupMemoryBarrierWithGroupSync",
        "InterlockedAdd", "InterlockedAnd", "InterlockedCompareExchange", "InterlockedCompareStore", "InterlockedExchange",
        "InterlockedMax", "InterlockedMin", "InterlockedOr", "InterlockedXor", "InterlockedAddF32",
        "WaveActiveAllEqual", "WaveActiveAllTrue", "WaveActiveAnyTrue", "WaveActiveBallot", "WaveActiveBitAnd", "WaveActiveBitOr",
        "WaveActiveBitXor", "WaveActiveCountBits", "WaveActiveMax", "WaveActiveMin", "WaveActiveProduct", "WaveActiveSum",
        "WaveGetLaneCount", "WaveGetLaneIndex", "WaveIsFirstLane", "WavePrefixCountBits", "WavePrefixProduct", "WavePrefixSum",
        "WaveReadLaneAt", "WaveReadLaneFirst", "WaveShuffle", "QuadReadAcrossDiagonal", "QuadReadAcrossX", "QuadReadAcrossY", "QuadReadLaneAt",
        "NonUniformResourceIndex", "static_assert", "defaultValue", "sizeof", "alignof", "countof", "printf",
    ];

    /// <summary>The functions the Spine gives every program.</summary>
    private static readonly string[] Spine =
    [
        "has", "get", "at", "Count", "count", "relations", "entityOf", "isAlive", "parentOf", "childAt", "childCount", "childIndex",
        "sampleSurface", "sampleSurfaceLod", "loadSurface", "storeSurface", "sampleTexture", "sampleTextureLod", "loadTexture",
        "sampleTextureArray", "sampleTextureArrayLod", "itemInput", "sceneSave", "sceneLoad", "sceneInstance", "print", "assert",
    ];

    private static readonly HashSet<string> Called = [.. Functions, .. Spine];

    private static readonly HashSet<string> Types =
    [
        "int8_t", "int16_t", "int32_t", "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "float16_t", "float32_t", "float64_t",
        "vector", "matrix", "bool2x2", "bool3x3", "bool4x4", "Atomic", "Ptr", "Array", "Optional", "Tuple",
        "RWTexture2D", "RWTexture2DArray", "RWTexture3D", "Texture2DArray", "Texture3D", "TextureCube", "Sampler2DArray", "Sampler3D", "SamplerCube",
        "StructuredBuffer", "RWStructuredBuffer", "ByteAddressBuffer", "RWByteAddressBuffer", "ParameterBlock", "SamplerComparisonState",
        "float2x3", "float2x4", "float3x2", "float3x4", "float4x2", "float4x3",
        "ITexelElement", "string",
        "FrameSlice", "Spawned", "Despawned", "Deleted", "Added", "Removed", "TagAdded", "TagRemoved", "RelationAdded", "RelationRemoved",
    ];

    private static readonly HashSet<string> Values =
        ["cmd", "frameArena", "time", "dt", "beat", "frameIndex", "screenSize", "passSurface", "entityCount", "ENTITY_NONE", "FinalFrame"];

    /// <summary>What a shader stack has besides: what its host gives and its compiler writes (<see cref="TextLiterals"/>, <c>present</c>).</summary>
    private static readonly Dictionary<string, TokenKind> Stack = new()
    {
        ["text"] = TokenKind.Function,
        ["present"] = TokenKind.Function,
        ["KeyCode"] = TokenKind.LibraryType,
        ["screenTexture"] = TokenKind.LibraryConstant,
        ["itemTexture"] = TokenKind.LibraryConstant,
        ["depthTexture"] = TokenKind.LibraryConstant,
        ["frame"] = TokenKind.LibraryConstant,
        ["each"] = TokenKind.Keyword,
        ["pass"] = TokenKind.Keyword,
    };

    private static readonly HashSet<string> Keywords =
        ["groupshared", "precise", "nointerpolation", "typealias", "extern", "export", "override", "mutating", "where", "is", "as", "none", "nullptr", "__subscript", "property", "newValue", "associatedtype", "func", "spirv_asm", "OpCapability", "OpExtension", "OpReadClockKHR"];

    /// <summary>What a bare name is when neither the code nor a module declares it; null when it is none of these.</summary>
    /// <param name="frames">Whether the code is a frame list's, not a shader stack's.</param>
    public static TokenKind? KindOf(string name, bool frames) => !frames && Stack.TryGetValue(name, out TokenKind kind) ? kind
        : Called.Contains(name) ? TokenKind.Function
        : Types.Contains(name) ? TokenKind.Type
        : Values.Contains(name) ? TokenKind.LibraryConstant
        : Keywords.Contains(name) ? TokenKind.Keyword
        : IsSemantic(name) ? TokenKind.Attribute
        : null;

    /// <summary>Whether a name is where a stage's input or output goes: <c>SV_Position</c>, <c>TEXCOORD0</c>, <c>COLOR0</c>.</summary>
    private static bool IsSemantic(string name) => name.StartsWith("SV_", StringComparison.Ordinal)
        || name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is "TEXCOORD" or "COLOR";
}
