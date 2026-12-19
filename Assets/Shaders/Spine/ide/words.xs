module ide.words;
use engine.text;
use ide.requests;

// The words of the IDE's panels (ide.game_panel): sixteen characters at most, four a uint, low byte first, written into
// a TextLine by ideSetText. A label says its verb's words (ideWordsOf), or one of the few that say more (IdeTextMenu*,
// IdeTextReadout, IdeTextCut).

/// Labels that aren't a verb's: the menus' heads, the readout, the words saying where a paused frame is cut.
public const uint IdeTextMenuScene = 100u, IdeTextMenuWorld = 101u, IdeTextReadout = 102u, IdeTextCut = 103u;

const uint4 IdeTextPause = uint4(0x53554150u, 0x00000045u, 0x00000000u, 0x00000000u);            // "PAUSE"
const uint4 IdeTextPlay = uint4(0x59414C50u, 0x00000000u, 0x00000000u, 0x00000000u);             // "PLAY"
const uint4 IdeTextStep = uint4(0x50455453u, 0x00000000u, 0x00000000u, 0x00000000u);             // "STEP"
const uint4 IdeTextRun = uint4(0x204E5552u, 0x00733031u, 0x00000000u, 0x00000000u);              // "RUN 10s"
const uint4 IdeTextBackSecond = uint4(0x7320312Du, 0x00000000u, 0x00000000u, 0x00000000u);       // "-1 s"
const uint4 IdeTextBackFrame = uint4(0x6620312Du, 0x00000000u, 0x00000000u, 0x00000000u);        // "-1 f"
const uint4 IdeTextReplay = uint4(0x4C504552u, 0x00005941u, 0x00000000u, 0x00000000u);           // "REPLAY"
const uint4 IdeTextSnap = uint4(0x50414E53u, 0x00000000u, 0x00000000u, 0x00000000u);             // "SNAP"
const uint4 IdeTextBack = uint4(0x4B434142u, 0x00000000u, 0x00000000u, 0x00000000u);             // "BACK"
const uint4 IdeTextReset = uint4(0x45534552u, 0x00000054u, 0x00000000u, 0x00000000u);            // "RESET"
const uint4 IdeTextTape = uint4(0x45564153u, 0x50415420u, 0x00000045u, 0x00000000u);             // "SAVE TAPE"
const uint4 IdeTextPlayIt = uint4(0x59414C50u, 0x00000020u, 0x00000000u, 0x00000000u);           // "PLAY "
const uint4 IdeTextEdit = uint4(0x54494445u, 0x00000000u, 0x00000000u, 0x00000000u);             // "EDIT"
const uint4 IdeTextStop = uint4(0x504F5453u, 0x00000000u, 0x00000000u, 0x00000000u);             // "STOP"
const uint4 IdeTextSaveScene = uint4(0x45564153u, 0x45435320u, 0x0000454Eu, 0x00000000u);        // "SAVE SCENE"
const uint4 IdeTextSaveWorld = uint4(0x45564153u, 0x524F5720u, 0x0000444Cu, 0x00000000u);        // "SAVE WORLD"
const uint4 IdeTextLoadWorld = uint4(0x44414F4Cu, 0x524F5720u, 0x0000444Cu, 0x00000000u);        // "LOAD WORLD"
const uint4 IdeTextNodeBack = uint4(0x4F4E203Cu, 0x00004544u, 0x00000000u, 0x00000000u);         // "< NODE"
const uint4 IdeTextNodeOn = uint4(0x45444F4Eu, 0x00003E20u, 0x00000000u, 0x00000000u);           // "NODE >"
const uint4 IdeTextFixture = uint4(0x54584946u, 0x20455255u, 0x00000000u, 0x00000000u);          // "FIXTURE "
const uint4 IdeTextNoFixture = uint4(0x46204F4Eu, 0x55545849u, 0x00004552u, 0x00000000u);        // "NO FIXTURE"
const uint4 IdeTextTriangles = uint4(0x41495254u, 0x454C474Eu, 0x00000053u, 0x00000000u);        // "TRIANGLES"
const uint4 IdeTextUv = uint4(0x00005655u, 0x00000000u, 0x00000000u, 0x00000000u);               // "UV"
const uint4 IdeTextInspect = uint4(0x50534E49u, 0x00544345u, 0x00000000u, 0x00000000u);          // "INSPECT"
const uint4 IdeTextUndefined = uint4(0x00004255u, 0x00000000u, 0x00000000u, 0x00000000u);        // "UB"
const uint4 IdeTextValues = uint4(0x554C4156u, 0x00000045u, 0x00000000u, 0x00000000u);           // "VALUE"
const uint4 IdeTextCost = uint4(0x54534F43u, 0x00000000u, 0x00000000u, 0x00000000u);             // "COST"
const uint4 IdeTextCompare = uint4(0x504D4F43u, 0x00455241u, 0x00000000u, 0x00000000u);          // "COMPARE"
const uint4 IdeTextFit = uint4(0x00544946u, 0x00000000u, 0x00000000u, 0x00000000u);              // "FIT"
const uint4 IdeTextFull = uint4(0x30383031u, 0x00000000u, 0x00000000u, 0x00000000u);             // "1080"
const uint4 IdeTextHalf = uint4(0x00303435u, 0x00000000u, 0x00000000u, 0x00000000u);             // "540"
const uint4 IdeTextQuarter = uint4(0x00303732u, 0x00000000u, 0x00000000u, 0x00000000u);          // "270"
const uint4 IdeTextScene = uint4(0x4E454353u, 0x00000045u, 0x00000000u, 0x00000000u);            // "SCENE"
const uint4 IdeTextSceneEdit = uint4(0x4E454353u, 0x45203A45u, 0x00544944u, 0x00000000u);        // "SCENE: EDIT"
const uint4 IdeTextScenePlay = uint4(0x4E454353u, 0x50203A45u, 0x0059414Cu, 0x00000000u);        // "SCENE: PLAY"
const uint4 IdeTextWorld = uint4(0x4C524F57u, 0x00000044u, 0x00000000u, 0x00000000u);            // "WORLD"
const uint4 IdeTextGame = uint4(0x454D4147u, 0x00000020u, 0x00000000u, 0x00000000u);             // "GAME "
const uint4 IdeTextSep = uint4(0x207C2020u, 0x00000020u, 0x00000000u, 0x00000000u);              // "  |  "
const uint4 IdeTextFrame = uint4(0x207C2020u, 0x61726620u, 0x0020656Du, 0x00000000u);            // "  |  frame "
const uint4 IdeTextSeconds = uint4(0x00007320u, 0x00000000u, 0x00000000u, 0x00000000u);          // " s"
const uint4 IdeTextTapeAt = uint4(0x207C2020u, 0x70617420u, 0x00002065u, 0x00000000u);           // "  |  tape "
const uint4 IdeTextOf = uint4(0x0000002Fu, 0x00000000u, 0x00000000u, 0x00000000u);               // "/"
const uint4 IdeTextBackTo = uint4(0x207C2020u, 0x63616220u, 0x6F74206Bu, 0x00000020u);          // "  |  back to "
const uint4 IdeTextReplaying = uint4(0x207C2020u, 0x50455220u, 0x4959414Cu, 0x0000474Eu);        // "  |  REPLAYING"
const uint4 IdeTextStopped = uint4(0x207C2020u, 0x4F545320u, 0x44455050u, 0x00000000u);          // "  |  STOPPED"
const uint4 IdeTextNoGame = uint4(0x67206F6Eu, 0x20656D61u, 0x00746579u, 0x00000000u);           // "no game yet"
const uint4 IdeTextHeld = uint4(0x207C2020u, 0x6C656820u, 0x00000064u, 0x00000000u);             // "  |  held"
const uint4 IdeTextPreview = uint4(0x56455250u, 0x00574549u, 0x00000000u, 0x00000000u);          // "PREVIEW"

/// Up to sixteen characters, four a uint low byte first, to the first 0.
public void ideSetText(inout TextLine t, uint4 words)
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
    if (verb == IdeRequestToggle) return paused ? IdeTextPlay : IdeTextPause;
    if (verb == IdeRequestStep) return IdeTextStep;
    if (verb == IdeRequestFast) return IdeTextRun;
    if (verb == IdeRequestBackSecond) return IdeTextBackSecond;
    if (verb == IdeRequestBackFrame) return IdeTextBackFrame;
    if (verb == IdeRequestReplay) return IdeTextReplay;
    if (verb == IdeRequestSnap) return IdeTextSnap;
    if (verb == IdeRequestRestore) return IdeTextBack;
    if (verb == IdeRequestReset) return IdeTextReset;
    if (verb == IdeRequestTape) return IdeTextTape;
    if (verb == IdeRequestEdit) return IdeTextEdit;
    if (verb == IdeRequestPlay) return IdeTextPlay;
    if (verb == IdeRequestStop) return IdeTextStop;
    if (verb == IdeRequestSaveScene) return IdeTextSaveScene;
    if (verb == IdeRequestSaveWorld) return IdeTextSaveWorld;
    if (verb == IdeRequestLoadWorld) return IdeTextLoadWorld;
    if (verb == IdeRequestNodeBack) return IdeTextNodeBack;
    if (verb == IdeRequestNodeOn) return IdeTextNodeOn;
    if (verb == IdeRequestTriangles) return IdeTextTriangles;
    if (verb == IdeRequestUv) return IdeTextUv;
    if (verb == IdeRequestInspect) return IdeTextInspect;
    if (verb == IdeRequestUndefined) return IdeTextUndefined;
    if (verb == IdeRequestValues) return IdeTextValues;
    if (verb == IdeRequestCost) return IdeTextCost;
    if (verb == IdeRequestCompare) return IdeTextCompare;
    if (verb == IdeRequestSizeFit) return IdeTextFit;
    if (verb == IdeRequestSizeFull) return IdeTextFull;
    if (verb == IdeRequestSizeHalf) return IdeTextHalf;
    if (verb == IdeRequestSizeQuarter) return IdeTextQuarter;
    return uint4(0u, 0u, 0u, 0u);
}
