// Indirect compute dispatch args prepared on the GPU: reads a uint count from
// a graph buffer and writes { ceil(count / threads), 1, 1 } (clamped to 65535)
// into the material's DispatchArgs buffer at slot * 3.
//
// SDL_GPU's compute layout: read-only storage set 0, read-write set 1, uniforms set 2.

struct Prep
{
    uint threads;
    uint slot;
    uint pad0;
    uint pad1;
};

[[vk::binding(0, 0)]] StructuredBuffer<uint> count;
[[vk::binding(0, 1)]] RWStructuredBuffer<uint> args;
[[vk::binding(0, 2)]] ConstantBuffer<Prep> prep;

[shader("compute")]
[numthreads(1, 1, 1)]
void main()
{
    uint n = count[0];
    uint groups = prep.threads > 1 ? (n + prep.threads - 1) / prep.threads : n;
    uint at = prep.slot * 3;
    args[at] = min(groups, 65535u);
    args[at + 1] = 1;
    args[at + 2] = 1;
}
