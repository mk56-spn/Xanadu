module learn.new_shader;

// A first look, in two files. This one says what an entity wearing it holds: a component, plain data the CPU writes
// through GpuBridge (or a system spawns on the GPU). Its look, what each of its pixels shows, lives in
// Fragments/learn/new_shader.frag.xs and reads this component; any entity with a DrawRect and a NewShader shows it.
public component NewShader {
    /// The blob's colour; a field's value after `=` is what it holds until something sets it.
    float4 tint = float4(1, 0.84, 0, 1);
}
