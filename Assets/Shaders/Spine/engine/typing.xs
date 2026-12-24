module engine.typing;
using engine.input;

// Typed characters and the clipboard, through the host (HostCore/SpineTyping.cs). Widgets that edit text use this module;
// ui.field is one. Keys (engine.input) has the keys themselves, for shortcuts and games.

/// The characters typed or pasted since the last frame, as code points. The keyboard layout and the input method have been
/// applied. Empty unless setTyping turned typing on.
public inbox uint typedText[256];

/// `active` is 1 while the host should send typed characters. `pastes` and `copies` count the requests so far.
public struct TypingRequest { uint active; uint pastes; uint copies; uint copiedCount; };
outbox TypingRequest typingRequest[1];
outbox uint copiedText[64];

/// Turns typing on or off. An input method shows its window only while it is on.
public void setTyping(bool active) { typingRequest[0].active = active ? 1 : 0; TextFocus.typing = active; }

/// Requests the clipboard's text. It arrives in typedText a few frames later.
public void requestPaste() { typingRequest[0].pastes++; }

/// Copies text to the clipboard: call copyChar for each character (64 at most), then copyChars with their number.
public void copyChar(uint i, uint point) { if (i < 64) copiedText[i] = point; }
public void copyChars(uint count) { typingRequest[0].copiedCount = min(count, 64); typingRequest[0].copies++; }
