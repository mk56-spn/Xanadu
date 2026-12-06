# XSlang analysis on the ECS

> Plan, 2026-12-06. Replaces the editor's regex analysis (164 patterns over 54 files: colours, faded names, rename,
> usages, go-to, completions) and XSlang's own `Checks` with one front end whose results are entities. Steps 1–4
> done (§6).

## 1. The idea in one picture

Today every editor feature re-reads the raw text with its own guesses. Instead the code is read **once**, into
entities, and then **layers** of systems add facts to them, one layer at a time. Every feature reads the facts.

```
text ──► LEX ──► PARSE ──► NAME ──► RESOLVE ──► LINT ──► PAINT
         words   items     what's   each use    one      colours,
                 + parts   declared  → its       rule a   faded,
                           where     declaration system   hover
```

The "ID that says what a word is" is an entity: every declaration is one, and every use of a name **links** to it.

## 2. What the entities are

Components are data named for what the data is (agents.md). Kinds are tags.

```
file entity          Label("bends.xs"), SourceText
  └ word entity      At(line, start, end), Word("look")              tags: Name | Number | Punct | Text | Comment
  └ item entity      At(...), Word("look")                           tags: Function | System | List | Image | Resource |
                                                                           Inbox | Outbox | Block | Component | Tag |
                                                                           Query | Uniform | Texture | Local | Field
      └ part entity  (a system's header pieces: its domain, each reads / writes / after name, its repeat, its when)
problem entity       At(...), Message("look is never used")          tags: Error | Warning;  link: About → the item
```

Links (Friflo `ILinkComponent`, indexed both ways):

| Link | From → to | Means |
|---|---|---|
| `Means` | a use (word) → the item it names | "this `look` is that function" |
| `Declares` | an item → its name word | where to jump, what to rename |
| `About` | a problem → the item or word | what the squiggle sits on |

So the questions every feature asks become ECS calls, not text searches:

| Feature | Today | On the ECS |
|---|---|---|
| colour of a word | guess from neighbouring text | the tags of the item its `Means` points at |
| never used | regex declarations, count matching words | an item with no incoming `Means` links |
| rename | regex every place, then filter | the item's incoming `Means` links, plus its `Declares` |
| go to definition | regex search | follow `Means`, then `Declares` |
| usages | regex search | the item's incoming `Means` links |
| problems | `XsError` thrown at the first one | every problem entity, all at once |

## 3. The layers

Each layer is a `SystemGroup`; each system in it does **one** thing and is named for it. Reading the group list is
reading what the compiler checks, in order. A later layer only reads what earlier ones wrote.

```
Lex        SplitWords               text → word entities, each tagged by what it looks like
Parse      ReadDeclarations          list/image/… lines → item entities with their kind tag
           ReadSystems               system headers → system items + part entities (domain, reads, writes, after, …)
           ReadSlangItems            functions, structs, consts, uniforms → items
           ReadLocals                a body's own declarations (let, var, typed locals, parameters) → Local items, scoped
Name       IndexNames                every item gets its Word as an indexed value, per scope (file, body, block)
Resolve    ResolveUses               each Name word → Means link to the nearest item of that name, or tag Unknown
           ResolveMembers            a.b: b → the field of a's type, when a's type is known
Lint       (one system a rule; each says its rule in its first line)
           DeclaredOnce              "a name is declared once in its scope"
           HistoryNamesAnImage       "[History(x)] names an image"
           AccessIsDeclared          "a system's body names only lists it owns or says reads / writes"
           MergeInAFragment          "merge sits in an each fragment block"
           WritersAreOrdered         "two systems writing one thing are ordered by after"
           WholeDivision             "n / 3 on whole numbers is flagged"            (today's XS002)
           NeverUsed                 "an item nothing Means is faded"
           NeverRead                 "a local given values nothing reads is faded"
Paint      ColourWords               each word's colour from its own tag or its Means target's tags
```

A lint system reads like its rule. Pseudocode for two:

```csharp
/// Rule: [History(x)] names an image.
struct HistoryNamesAnImage : IEachEntity<History>
    Execute(ref History h, int id)
        Entity source = h.Source.Means;               // resolved in Resolve
        if (!source.Tags.Has<Image>())
            problem(id, $"[History] names an image, and {source.Word} isn't one");

/// Rule: an item nothing uses is faded.
struct NeverUsed : IEachEntity<Word>  (filter: any item tag, without Entry)
    Execute(ref Word w, int id)
        if (store.GetEntityById(id).GetIncomingLinks<Means>().Count == 0)
            fade(id, "never used");
```

## 4. Where it runs

- **One front end for both.** The compiler (`XsStack.Lower`) and the editor read the same store. The compiler stops
  if any `Error` problem exists; the editor shows them all. `Checks.cs` becomes the Lint layer; `XsError` throws go.
- **Per edit:** the changed file's subtree is deleted and lexed again; Name, Resolve, Lint and Paint run over the
  whole stack (a stack is a few thousand words: microseconds to a few ms). Each editor session has its own store.
- **Errors keep going:** a line the parser can't read becomes a `Problem` and the parser skips to the next `;` or
  `}`, so one typo doesn't blank the colours of the whole file.

## 5. Order of work

1. The store, Lex and Parse for XSlang's own layer (declarations, system headers), with the problems as entities.
   The compiler reads the typed program from the store; `XSlang` tests green.
2. Name + Resolve for the XSlang layer; Paint for it. The editor's colours for XSlang words come from the store.
3. Lint: `Checks` moved rule by rule into systems.
4. Bodies: Locals, Resolve inside bodies (§6), then NeverUsed / NeverRead / rename / usages / go-to move over and
   their regex files are deleted, one feature at a time.
5. Completions last (they read the store for what's in scope at the caret).

## 6. Progress

- [x] Step 1 (2026-12-06): `XSlang/Analysis/`. `Analysis.Of(files)` makes the store and runs Lex (`SplitWords`), Parse
      (`ReadItems`: the recursive-descent parser, now recovering per item), Resolve (`ResolveUses`: top-level names
      only) and Lint (`Checks` moved into fourteen one-rule systems under `Analysis/Rules/`). The compiler reads
      `Analysis.Compiled` (the program, or the first problem); `Checks` keeps only the reserved names.
- [x] Step 2 (2026-12-06): the parser marks the words it reads as XSlang's own (`Word.Keyword`); a Paint layer
      (`PaintWords`) gives each word a `Role` (keyword, system, function, type, value) from that and its `Means`
      target. The editor's background reading analyses an `.xs` file with its stack's other files
      (`HostCore/.../WordRoles.cs`) and takes those roles over its own colours. The tokenizer's context guessing for
      XSlang words (`XsWords.Kind`) is gone; `XsWords.BeforeAName` stays for the regex guessers until step 4.
- [x] Step 3 (2026-12-06): the parser takes whatever attributes are written (`Item.Said`) and reads a size or a value
      where one may stand; which attributes go where, and which go together, are nine lint rules
      (`Analysis/Rules/Attributes.cs`). Parse only refuses what it can't read.
- [x] Step 4 (2026-12-06): bodies. A Bodies layer reads scopes (`ReadScopes`: a system, a function from its
      parameters, a struct's body, a loop from its header, any block; each an entity in the tree, a top-level one under
      its item) and what they declare (`ReadLocals`: parameters, locals, `let`, fields, methods, a domain's names),
      each a `Named` entity under its scope. Resolve is scope-aware (`ResolveUses`: the nearest scope's declaration, a
      local only once declared, else the stack's item), resolves members by their receiver's type (`ResolveMembers`),
      and tags how each use uses its target (`ReadAccess`: `Word.Given`, `Word.Changed`). A Fade layer tags what does
      nothing (`NeverUsed`, `NeverRead`, `NeverGiven`). `Names` reads all of it for the editor; fading
      (`SlangUnused`), rename and go-to (`SlangRename`), usages (`SlangUsages`) and the globals' and fields' colours
      (`SlangDeclared`) are thin readers of it now, their regex gone. The editor makes one analysis per text version,
      off the frame, and the caret's usages read that one. Plain Slang constants now carry their name (`Parser.Variable`).
      The refactors then moved too (2026-12-06): `XSlang.Code` is one text analysed for them (blanked code, tokens,
      functions and systems from the scopes, each local's declaration, written type and uses from the links), and
      inline variable, extract variable, extract function, the measure fix and the call hierarchy read it; signature
      help only needs the blanked text, lexed. `SlangNames`, the last regex name reader, is deleted. The call
      hierarchy reads its texts through Bodies only (`Analysis.Scoped`), in parallel. A generic function
      (`paint<M : IShape>(…) { }`) is now a function scope, not a plain block. `XsWords.BeforeAName` is left only for
      the colour conversions' reading of compiled code.
- [ ] Step 5: completions.

## 7. Decisions and open points

1. **The ECS inside XSlang: Friflo (user, 2026-12-06).** XSlang references Friflo like the rest of the project.
2. **Slang inside bodies (open; (a) assumed until said otherwise).** Bodies are Slang. Either (a) our Parse reads the Slang we need ourselves (locals,
   parameters, calls, fields: a small subset, no guessing, but our own code to keep), or (b) we ask Slang's own
   language server (`slangd`) for each word's kind and add its answers as tags. (a) is all in the ECS and works
   offline of Slang; (b) is exact for library code but is a process to run and talk to. Proposal: (a), with the
   library's types and functions read from the library files by the same parser.
