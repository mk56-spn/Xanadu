module engine.rich.dispatch;
using engine.rich.glyphs;

// Which of the engine's effects is which: XSlang.Frames.RichEffects writes this module when it compiles a program.

public uint _richEffectKinds(uint id) { return 0u; }
public void _richEffectDefaults(uint id, out uint args[6]) { args[0] = 0u; args[1] = 0u; args[2] = 0u; args[3] = 0u; args[4] = 0u; args[5] = 0u; }
public uint _richEffectParam(uint id, uint keyHash, out uint kind) { kind = 0u; return 6u; }
public uint _richEffectSlotKind(uint id, uint slot) { return 0u; }
public void _richApplyLetter(uint id, inout Letter l, float amount, uint args[6]) { }
public void _richSizeInk(uint id, inout Ink ink, float amount, uint args[6]) { }
public void _richSizeUnder(uint id, inout Under u, float amount, uint args[6]) { }
public void _richApplyInk(uint id, inout Ink ink, float amount, uint args[6]) { }
public void _richApplyUnder(uint id, inout Under u, float amount, uint args[6]) { }
