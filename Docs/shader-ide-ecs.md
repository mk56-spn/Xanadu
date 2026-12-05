# Shader IDE as ECS

The shader IDE (`Tools/Shaders` + `HostCore/Tools/ShaderEditing`, ~13k lines) is UI built from ECS nodes, but
its *logic* is an object graph: `ShaderToolApp.Tick` calls `_code.Update`, `_plan.Show(_code, …)`,
`_footer.Update(_code, …)`, `RunStrip.Show(_code, …)`, `_explorer.Show(…6 args…)` in a fixed order, and every panel
reaches into `ShaderCodeEditor` for what it needs. Signals already exist (`WorkspaceSignals`, `ToolCommand`) but
are funnelled into a `List<object> _asked` and switched on by type.

The goal is **compartments, not speed**: each concern is a system that reads and writes components on a few
entities, so a panel can be understood, tested and removed without reading the app class, and the docs' embedded
editors (`SlottedShaderEditors`) run on the same systems instead of hosting their own copy of the object graph.

## 1. Entities

| Entity | Tags / components | Was |
|---|---|---|
| **Stack** (one per stack on the shelf) | `ShelvedStack`, `Name` (its path, indexed), `UnsavedFiles` (edits, only while they differ), `SavedFiles` (as last read/saved), `Still` (Lab stacks), `Selected` (the open one) | `StackShelf._files`, `Unsaved` dict, `_picked` / `_wanted`, `_disk` |
| **Folder** | phase 3, with the explorer; until then one entity holds `ShaderPlaces` (the disk's list) | `ShaderPlace` list |
| **Session** (one per open editor: the tool's, each docs slot's) | `ShaderSession`, `Subject` → its stack, `SessionEditor` (the editor object until phase 2), `GraphShown` / `TrianglesShown` / `UvShown`, `Covered` (docs over it) | `ShaderCodeEditor` itself, `ShaderToolApp`'s flags |
| **Text** (each text the session holds) | `Owner` → session, `Name`, `TextDoc` (buffer + history), `TextProblems`, `StackText` / `LibraryText` / `GeneratedText`, `ReadOnly` | `Tab` class |
| **Group** (a view of the code: SPLIT makes two) | its column node in the views' row (`ViewRow`): `CodeView`, `ViewParts`, `Selected` on the one with the keys | `EditorGroups` / `EditorGroup` |
| **Tab** | its button in the group's strip: `EditorTab`, `Subject` → text, `FirstRow`, `Picked` while shown, `LastFile` | `Tab` class |
| **Compile** | on the session: `Compiling { Task }`, `Compiled { version, build, problems }` | `_compiling`, `_compiledVersion`, `_shownProblems` |
| **Preview** | child of the session: `PreviewTarget`, `RunClock`, `Overlays` (`On` per overlay as tags), `PointerAt` | `EffectPreview`, `PreviewRun`, `_showTriangles/_showUv` |
| **Grid card** | `StackCard`, `Subject` → its stack; thumbnail and name found through the tree | `ShaderGrid`'s index lists |

Data that is genuinely a data structure (a `TextBuffer`, a `StackGraph`, a `PreviewBuild`) stays a C# object
inside one component. What goes away is objects that *orchestrate* other objects.

## 2. Systems, in frame order

1. `DocsKeysSystem` — the backtick / Escape (today `ShaderDocs.ReadKeys` in `BeforeSystems`); adds `Blocks` on the tool.
2. `ShelfSystem` — handles `OpenStack`, `MakeStack`, `MakeFolder`, `RenamePlace`, `MovePlace`, `DeletePlace` and the
   grid's picks as signals on the shelf entity (no `_asked` list); owns `ShaderStacks.Store` calls; moves `Selected`.
3. `SessionSystem` — `Selected` moved, or `Revert` → builds or rebuilds the session's subtree for that stack; keeps
   the old stack's edits in its `StackFiles` (today `Pick` / `Keep` / `Reopen`).
4. `GroupSystem` / `TabSystem` — open, close, focus, split; `OpenStackFile`, `RenameStackFile`, `RemoveStackFile`.
5. `CompileSystem` — settle timer, start off-frame, collect, problems onto their tabs. The heart of today's
   `ShaderCodeEditor.Compile.cs`.
6. `PreviewSystem` — camera, handles, pixel inspector, pixel maps (follows the value map's caret line), run clock, stand-ins (the middle of `ShaderCodeEditor.Update`).
7. `ChangesSystem` — `StackFiles` vs `DiskFiles` → `Unsaved`, SAVE/REVERT disabled; `Save` signal writes.
8. Panels, each reading the session's components, none passed `_code`: `ChromeSystem` (status, problems list),
   `ExplorerSystem`, `PlanSystem` (resources/inspector), `FooterSystem` (data, perf, output), `RunStripSystem`,
   `ToolbarSystem` (`ToolCommand` → tags/signals: view mode, overlays, footer).
9. Render: `RenderOffscreen` walks the preview entities (`IEach`) instead of `_code?.Render`.

Every session system queries `ShaderSession`, so the docs' slots get compile, preview and chrome for free;
`SlottedShaderEditors` shrinks to "a slot node with `EditShaderStack` spawns a session".

## 3. Phases

**Progress (2026-12-04): phase 1 done.** `StackShelf`, `ShaderStills` and the app's `_picked`/`_wanted`/`_disk`/
`_asked` are gone: `ShelfSystem`, `StillSystem`, `SessionSystem`, `ChangesSystem` and `ToolbarSystem`
(`Tools/Shaders/Shelf`, `Tools/Shaders/Session`) run on the entities above. Explorer signals are handled per type
(deferred actions, as the level editor does).

**Progress (2026-12-04): phase 2 done.** Sessions live in HostCore (`HostCore/Tools/ShaderEditing/Sessions`): the
tool's session carries `ToolSession`, and each docs slot node *is* a session (`SlotSessionSystem`, its stack a
`FilePath`), so `SlottedShaderEditors` is gone. The host steps `SessionSystems` after the UI's frame, in order:
`SlotSessionSystem` (docs slots built once laid out), `SessionRunSystem` (the code views: groups, popups, graph,
files), `PreviewSystem` (box, camera, handles, inspector, clips, clock, stand-ins), `CompileSystem` (settle timer,
off-frame task, results; asked at once with the `CompileNow` tag) and `ChromeSystem` (bar, problems, guide). State
is on the session (`CompileState`, `CompileStatus`, `PreviewPlace`, `ClipsRead`, `GuideLines`); `ShaderSessions`
renders and closes them. The parts (view, handles, chrome, tuning…) are still objects built and owned by
`ShaderCodeEditor`, which the systems reach through internal accessors; they become components with phase 3 (the
panels) and the editor shrinks to the texts and their views in phase 4.

**Progress (2026-12-04): phase 3 done.** The panels are the tool's systems (`Tools/Shaders/Panels`): `PlanSystem`,
`FooterSystem` (DATA, PERF, OUTPUT), `RunStripSystem` and `ExplorerSystem`, each finding the tool's session with
`Session.Shown` and reading only its components: `ShaderPreview`, `LastBuild`, `SessionPlan`, `Fixtures`,
`GraphBoard`, `TunedValues`, `CaretOn`, `StackFilesShown` (`Sessions/BuildComponents.cs`). What they ask of the
texts is a signal on the session (`GoToDeclaration`, `GoToPlace`, `ChecksFailing`, `WatchedValues`, `PerfNotes`),
handled by its editor while it is the session's editor. Still in the tool's `Tick` and reading the editor: the
search palette and the view mode (GRAPH / SPIR-V / code), which are about the texts and go with phase 4; the
toolbar's text actions (show code, SPIR-V, focus) likewise.

**Progress (2026-12-04): phase 4 done, but for the view mode.** A session's texts are entities
(`Sessions/Texts.cs`, `TextComponents.cs`): `Owner` the session, `Name`, `TextDoc`, `TextProblems`, the kind a tag
(`StackText`, `LibraryText` + `FilePath` + `SavedText`, `GeneratedText`), the UI's `ReadOnly` while locked; the `Tab`
class is gone and the stack's files are the session's incoming links. Each view is its column node (`CodeView`,
`ViewParts`, `Selected` on the one with the keys) in a row carrying `ViewRow`; each tab is its button in the strip
(`EditorTab`, `Subject` the text, `FirstRow`, the UI's `Picked` while shown, `LastFile`). `EditorGroups` is gone:
`CodeViews` finds, splits and closes views, `ViewInputSystem` and `ViewDrawSystem` run them around the editor's
update. The search palette is a tool system (`ShaderSearch`) reading the session (`LibraryNames`, the texts, the
selected view) and asking with `GoToText`. Left in the tool's `Tick`: the view mode (GRAPH / SPIR-V / code) and the
toolbar's text actions, waiting on the WALL view mode being written beside them.

Each phase ends with the tool working (shots of `./run.sh shaders` and of a docs page with an editor) and the
old path deleted in the same phase.

1. **Shell.** Stack and folder entities, `ShelfSystem`, `SessionSystem`, `ChangesSystem`, `ToolbarSystem`.
   `ShaderToolApp` becomes the host plus `UseSystems`; `ShaderCodeEditor` is still one object, held by the
   session (the one interim handle, gone in phase 2).
2. **Session.** Split `ShaderCodeEditor.Update` into `CompileSystem`, `PreviewSystem`, `ChromeSystem`; the
   session's state becomes components. `SlottedShaderEditors` moves onto sessions.
3. **Panels.** Explorer, plan, footer, run strip read components instead of taking `_code`.
4. **Groups and tabs as entities.** Last, because the text editor's keys, popups and rename live here and touch
   the most code.

## 4. Decisions and open questions

- The UI `TextEditor`, its buffer and history stay objects (user, 2026-12-04): they are data, not orchestration.
- No after-layout step was needed (2026-12-04): layout runs on the GPU and `UiLayout.Box` reads the boxes it sent
  back (`Laid`), which don't change inside the CPU frame, so a system sees the same boxes wherever it runs.
  `UiRoot` is unchanged; the panels can be app systems in phase 3.
- Docs sessions never save: a `ReadOnlyFiles` tag on the session, checked by `ChangesSystem`?
