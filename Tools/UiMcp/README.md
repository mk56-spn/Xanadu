# UI MCP

Lets Claude use Xanadu's exes as a person does: real mouse and keys in, pictures and errors out.
`.mcp.json` registers it as `xanadu-ui`; it needs Python 3 and nothing installed.

| Tool | What it does |
| --- | --- |
| `launch` | Builds an exe (`shaders`, `game`, `level-editor`, `showcase`, `devtools`) and starts it hidden. One at a time. |
| `attach` | Uses one that is already running, such as the window you have open. |
| `act` | Does steps in turn, waits for them to take effect, returns a picture. |
| `look` | A picture, touching nothing. `part: [x, y, w, h]` shows only that part, pixel for pixel. |
| `close` | Closes what it launched; only lets go of what it attached to. |

```json
{"steps": [{"do": "click", "at": [514, 52]},
           {"do": "wheel", "at": [900, 500], "notches": 3, "hold": "Ctrl"},
           {"do": "drag", "at": [900, 500], "to": [700, 400], "button": "middle"},
           {"do": "key", "key": "Ctrl+Z"},
           {"do": "text", "text": "hello"}]}
```

Places are pixels of the 1920×1080 frame a full picture shows.

- **Errors:** every answer carries what the console said since the last one, and any GPU fault the kernel logged.
  After a lost device it refuses to act until the next `launch`, so one fault is never buried under the next.
- **Apart from your own run:** it builds into `artifacts/mcp` and keeps its settings in `~/.cache/xanadu/ui-mcp/data`
  (`private: false` uses yours). Logs are `~/.cache/xanadu/ui-mcp/<app>.log`.

## How it works

Every Debug exe listens on `$XDG_RUNTIME_DIR/xanadu/<exe>-<pid>.sock` (`HostCore/Control`): a line of JSON in, one out,
a connection each. Steps are pushed as SDL events (`External/MoonWorks/src/Input/GivenInput.cs`), so they go through all the
code a real mouse and keyboard do. This is the only way to fake input: extend `ControlStep` rather than add another.
`XANADU_HIDDEN=1` starts an exe without showing its window.
