module ide.words;
use engine.text;
use ide.asks;

// The words of the IDE's panels (ide.game_panel): sixteen characters at most, four a uint, low byte first, written into
// a TextLine by ideSay. A label says its verb's words (ideWordsOf), or one of the few that say more (IdeSayMenu*,
// IdeSayReadout, IdeSayCut).

/// Labels that aren't a verb's: the menus' heads, the readout, the words saying where a paused frame is cut.
public const uint IdeSayMenuScene = 100u, IdeSayMenuWorld = 101u, IdeSayReadout = 102u, IdeSayCut = 103u;

const uint4 IdeSayPause = uint4(0x53554150u, 0x00000045u, 0x00000000u, 0x00000000u);            // "PAUSE"
const uint4 IdeSayPlay = uint4(0x59414C50u, 0x00000000u, 0x00000000u, 0x00000000u);             // "PLAY"
const uint4 IdeSayStep = uint4(0x50455453u, 0x00000000u, 0x00000000u, 0x00000000u);             // "STEP"
const uint4 IdeSayRun = uint4(0x204E5552u, 0x00733031u, 0x00000000u, 0x00000000u);              // "RUN 10s"
const uint4 IdeSayBackSecond = uint4(0x7320312Du, 0x00000000u, 0x00000000u, 0x00000000u);       // "-1 s"
const uint4 IdeSayBackFrame = uint4(0x6620312Du, 0x00000000u, 0x00000000u, 0x00000000u);        // "-1 f"
const uint4 IdeSayReplay = uint4(0x4C504552u, 0x00005941u, 0x00000000u, 0x00000000u);           // "REPLAY"
const uint4 IdeSaySnap = uint4(0x50414E53u, 0x00000000u, 0x00000000u, 0x00000000u);             // "SNAP"
const uint4 IdeSayBack = uint4(0x4B434142u, 0x00000000u, 0x00000000u, 0x00000000u);             // "BACK"
const uint4 IdeSayReset = uint4(0x45534552u, 0x00000054u, 0x00000000u, 0x00000000u);            // "RESET"
const uint4 IdeSayTape = uint4(0x45564153u, 0x50415420u, 0x00000045u, 0x00000000u);             // "SAVE TAPE"
const uint4 IdeSayPlayIt = uint4(0x59414C50u, 0x00000020u, 0x00000000u, 0x00000000u);           // "PLAY "
const uint4 IdeSayEdit = uint4(0x54494445u, 0x00000000u, 0x00000000u, 0x00000000u);             // "EDIT"
const uint4 IdeSayStop = uint4(0x504F5453u, 0x00000000u, 0x00000000u, 0x00000000u);             // "STOP"
const uint4 IdeSaySaveScene = uint4(0x45564153u, 0x45435320u, 0x0000454Eu, 0x00000000u);        // "SAVE SCENE"
const uint4 IdeSaySaveWorld = uint4(0x45564153u, 0x524F5720u, 0x0000444Cu, 0x00000000u);        // "SAVE WORLD"
const uint4 IdeSayLoadWorld = uint4(0x44414F4Cu, 0x524F5720u, 0x0000444Cu, 0x00000000u);        // "LOAD WORLD"
const uint4 IdeSayNodeBack = uint4(0x4F4E203Cu, 0x00004544u, 0x00000000u, 0x00000000u);         // "< NODE"
const uint4 IdeSayNodeOn = uint4(0x45444F4Eu, 0x00003E20u, 0x00000000u, 0x00000000u);           // "NODE >"
const uint4 IdeSayFixture = uint4(0x54584946u, 0x20455255u, 0x00000000u, 0x00000000u);          // "FIXTURE "
const uint4 IdeSayNoFixture = uint4(0x46204F4Eu, 0x55545849u, 0x00004552u, 0x00000000u);        // "NO FIXTURE"
const uint4 IdeSayTriangles = uint4(0x41495254u, 0x454C474Eu, 0x00000053u, 0x00000000u);        // "TRIANGLES"
const uint4 IdeSayUv = uint4(0x00005655u, 0x00000000u, 0x00000000u, 0x00000000u);               // "UV"
const uint4 IdeSayInspect = uint4(0x50534E49u, 0x00544345u, 0x00000000u, 0x00000000u);          // "INSPECT"
const uint4 IdeSayUndefined = uint4(0x00004255u, 0x00000000u, 0x00000000u, 0x00000000u);        // "UB"
const uint4 IdeSayValues = uint4(0x554C4156u, 0x00000045u, 0x00000000u, 0x00000000u);           // "VALUE"
const uint4 IdeSayCost = uint4(0x54534F43u, 0x00000000u, 0x00000000u, 0x00000000u);             // "COST"
const uint4 IdeSayCompare = uint4(0x504D4F43u, 0x00455241u, 0x00000000u, 0x00000000u);          // "COMPARE"
const uint4 IdeSayFit = uint4(0x00544946u, 0x00000000u, 0x00000000u, 0x00000000u);              // "FIT"
const uint4 IdeSayFull = uint4(0x30383031u, 0x00000000u, 0x00000000u, 0x00000000u);             // "1080"
const uint4 IdeSayHalf = uint4(0x00303435u, 0x00000000u, 0x00000000u, 0x00000000u);             // "540"
const uint4 IdeSayQuarter = uint4(0x00303732u, 0x00000000u, 0x00000000u, 0x00000000u);          // "270"
const uint4 IdeSayScene = uint4(0x4E454353u, 0x00000045u, 0x00000000u, 0x00000000u);            // "SCENE"
const uint4 IdeSaySceneEdit = uint4(0x4E454353u, 0x45203A45u, 0x00544944u, 0x00000000u);        // "SCENE: EDIT"
const uint4 IdeSayScenePlay = uint4(0x4E454353u, 0x50203A45u, 0x0059414Cu, 0x00000000u);        // "SCENE: PLAY"
const uint4 IdeSayWorld = uint4(0x4C524F57u, 0x00000044u, 0x00000000u, 0x00000000u);            // "WORLD"
const uint4 IdeSayGame = uint4(0x454D4147u, 0x00000020u, 0x00000000u, 0x00000000u);             // "GAME "
const uint4 IdeSaySep = uint4(0x207C2020u, 0x00000020u, 0x00000000u, 0x00000000u);              // "  |  "
const uint4 IdeSayFrame = uint4(0x207C2020u, 0x61726620u, 0x0020656Du, 0x00000000u);            // "  |  frame "
const uint4 IdeSaySeconds = uint4(0x00007320u, 0x00000000u, 0x00000000u, 0x00000000u);          // " s"
const uint4 IdeSayTapeAt = uint4(0x207C2020u, 0x70617420u, 0x00002065u, 0x00000000u);           // "  |  tape "
const uint4 IdeSayOf = uint4(0x0000002Fu, 0x00000000u, 0x00000000u, 0x00000000u);               // "/"
const uint4 IdeSayBackTo = uint4(0x207C2020u, 0x63616220u, 0x6F74206Bu, 0x00000020u);          // "  |  back to "
const uint4 IdeSayReplaying = uint4(0x207C2020u, 0x50455220u, 0x4959414Cu, 0x0000474Eu);        // "  |  REPLAYING"
const uint4 IdeSayStopped = uint4(0x207C2020u, 0x4F545320u, 0x44455050u, 0x00000000u);          // "  |  STOPPED"
const uint4 IdeSayNoGame = uint4(0x67206F6Eu, 0x20656D61u, 0x00746579u, 0x00000000u);           // "no game yet"
const uint4 IdeSayHeld = uint4(0x207C2020u, 0x6C656820u, 0x00000064u, 0x00000000u);             // "  |  held"
const uint4 IdeSayPreview = uint4(0x56455250u, 0x00574549u, 0x00000000u, 0x00000000u);          // "PREVIEW"

/// Up to sixteen characters, four a uint low byte first, to the first 0.
public void ideSay(inout TextLine t, uint4 words)
{
    for (uint i = 0u; i < 16u; i++) {
        uint c = (words[i >> 2] >> ((i & 3u) * 8u)) & 0xFFu;
        if (c == 0u) return;
        textPut(t, c);
    }
}

/// A verb's words on its button or menu item; PAUSE says PLAY while paused.
public uint4 ideWordsOf(uint verb, bool paused)
{
    if (verb == IdeAskToggle) return paused ? IdeSayPlay : IdeSayPause;
    if (verb == IdeAskStep) return IdeSayStep;
    if (verb == IdeAskFast) return IdeSayRun;
    if (verb == IdeAskBackSecond) return IdeSayBackSecond;
    if (verb == IdeAskBackFrame) return IdeSayBackFrame;
    if (verb == IdeAskReplay) return IdeSayReplay;
    if (verb == IdeAskSnap) return IdeSaySnap;
    if (verb == IdeAskRestore) return IdeSayBack;
    if (verb == IdeAskReset) return IdeSayReset;
    if (verb == IdeAskTape) return IdeSayTape;
    if (verb == IdeAskEdit) return IdeSayEdit;
    if (verb == IdeAskPlay) return IdeSayPlay;
    if (verb == IdeAskStop) return IdeSayStop;
    if (verb == IdeAskSaveScene) return IdeSaySaveScene;
    if (verb == IdeAskSaveWorld) return IdeSaySaveWorld;
    if (verb == IdeAskLoadWorld) return IdeSayLoadWorld;
    if (verb == IdeAskNodeBack) return IdeSayNodeBack;
    if (verb == IdeAskNodeOn) return IdeSayNodeOn;
    if (verb == IdeAskTriangles) return IdeSayTriangles;
    if (verb == IdeAskUv) return IdeSayUv;
    if (verb == IdeAskInspect) return IdeSayInspect;
    if (verb == IdeAskUndefined) return IdeSayUndefined;
    if (verb == IdeAskValues) return IdeSayValues;
    if (verb == IdeAskCost) return IdeSayCost;
    if (verb == IdeAskCompare) return IdeSayCompare;
    if (verb == IdeAskSizeFit) return IdeSayFit;
    if (verb == IdeAskSizeFull) return IdeSayFull;
    if (verb == IdeAskSizeHalf) return IdeSayHalf;
    if (verb == IdeAskSizeQuarter) return IdeSayQuarter;
    return uint4(0u, 0u, 0u, 0u);
}
