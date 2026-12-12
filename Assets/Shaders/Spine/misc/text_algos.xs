module misc.text_algos;
use engine.font.sfnt;
use engine.font.linebreak;
use engine.font.bidi;

// Compile check and smoke run of the two text algorithms, engine.font.linebreak and engine.font.bidi, on a few
// strings; the results are read back from the list in a debugger or the IDE. Open: ./run.sh game --stack=misc/text_algos

string AlgoLatin = "Hello, world. It costs $1,000.50 (about) -5% off!\nNext line";
string AlgoCjk = "\xe6\x97\xa5\xe6\x9c\xac\xe8\xaa\x9e\xe3\x81\xae\xe3\x83\x86\xe3\x82\xad\xe3\x82\xb9\xe3\x83\x88\xe3\x80\x81\xe3\x81\xa7\xe3\x81\x99\xe3\x80\x82";
string AlgoMixed = "abc \xd7\x90\xd7\x91\xd7\x92 def 123 \xd7\x92\xd7\x93\xd7\x94 \xd9\x85\xd8\xb1\xd8\xad\xd8\xa8\xd8\xa7 45";

/// One thread: line breaks of two strings and the bidi order of a third, tallied into `state`.
system text_algos
    once
{
    list uint txt[24];     // a string's words, so fontUtf8 can read them through a pointer
    list uint state[160];   // 0 breaks in the latin text, 1 in the CJK text, 2 mandatory, 3 the run's length, 4 para level, 8.. the visual order

    for (uint w = 0u; w < 24u; w++) txt[w] = w < 15u ? AlgoLatin[w] : 0u;
    LbState s = lbStart();
    uint breaks = 0u;
    uint mandatory = 0u;
    uint i = 0u;
    for (uint step = 0u; step < 96u; step++) {
        if (i >= AlgoLatinLength) break;
        uint2 cp = fontUtf8(txt, i, AlgoLatinLength);
        uint2 nx = i + cp.y < AlgoLatinLength ? fontUtf8(txt, i + cp.y, AlgoLatinLength) : uint2(0u, 0u);
        uint r = lbStep(s, lbClass(cp.x), nx.y == 0u ? 0u : lbClass(nx.x));
        if (r == LbAllowed) breaks++;
        if (r == LbMandatory) mandatory++;
        i += cp.y;
    }
    state[0] = breaks;
    state[2] = mandatory;

    for (uint w = 0u; w < 24u; w++) txt[w] = w < 9u ? AlgoCjk[w] : 0u;
    s = lbStart();
    breaks = 0u;
    i = 0u;
    for (uint step = 0u; step < 96u; step++) {
        if (i >= AlgoCjkLength) break;
        uint2 cp = fontUtf8(txt, i, AlgoCjkLength);
        uint2 nx = i + cp.y < AlgoCjkLength ? fontUtf8(txt, i + cp.y, AlgoCjkLength) : uint2(0u, 0u);
        uint r = lbStep(s, lbClass(cp.x), nx.y == 0u ? 0u : lbClass(nx.x));
        if (r == LbAllowed) breaks++;
        i += cp.y;
    }
    state[1] = breaks;

    for (uint w = 0u; w < 24u; w++) txt[w] = w < 10u ? AlgoMixed[w] : 0u;
    BidiRun run = bidiStart();
    i = 0u;
    for (uint step = 0u; step < 96u; step++) {
        if (i >= AlgoMixedLength) break;
        uint2 cp = fontUtf8(txt, i, AlgoMixedLength);
        bidiPush(run, cp.x);
        i += cp.y;
    }
    bidiResolve(run, BidiAuto);
    bidiLine(run, 0u, run.count);
    state[3] = run.count;
    state[4] = run.para;
    for (uint k = 0u; k < run.count && k < 100u; k++) state[8u + k] = run.order[k];
}
