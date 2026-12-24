using XSlang.Frames;

namespace XSlang.Compiler;

/// <summary>
/// Front-end entry point for the 3-Doll Matryoshka Spine compiler:
/// runs <see cref="Analysis.Compile"/> (Lex -&gt; Parse -&gt; Bodies -&gt; Resolve -&gt; Lint, skipping editor Fade/Paint)
/// and lowers the validated AST directly into <see cref="SpineIr"/>.
/// </summary>
public static class SpineCompiler
{
    /// <summary>The files lowered to <see cref="SpineIr"/>; with <paramref name="guardLoops"/>, every loop guarded (<see cref="SpineLoopGuards"/>).</summary>
    public static CompileResult CompileFrontEnd(IEnumerable<(string Label, string Text)> files, bool guardLoops = false,
        IReadOnlyList<PackageManifest>? packages = null)
    {
        List<(string Label, string Text)> list = [.. files];
        if (packages is { Count: > 0 })
        {
            Analysis packaged = Analysis.Package(list, packages);
            if (packaged.HasErrors)
                return CompileResult.Fail(packaged.Problems);
            (List<(string Label, string Text)> rewritten, IReadOnlyDictionary<string, PackageNameRef> names) = PackageRewrite.Apply(packaged);
            Analysis analysis = Analysis.Compile(rewritten);
            if (analysis.HasErrors)
                return CompileResult.Fail(analysis.Problems.Select(p => new XsError(p.Label, p.Line, PackageRewrite.Demangle(p.Problem, names))));
            try
            {
                return CompileResult.Ok(SpineIrBuilder.Build(analysis.Program, guardLoops, names));
            }
            catch (XsError error)
            {
                throw new XsError(error.Label, error.Line, PackageRewrite.Demangle(error.Problem, names));
            }
        }

        Analysis plain = Analysis.Compile(list);
        if (plain.HasErrors)
            return CompileResult.Fail(plain.Problems);
        return CompileResult.Ok(SpineIrBuilder.Build(plain.Program, guardLoops));
    }
}

/// <summary>Lowers a validated <see cref="XsProgram"/> directly into <see cref="SpineIr"/> without regex passes.</summary>
public static class SpineIrBuilder
{
    public static SpineIr Build(XsProgram program, bool guardLoops = false, IReadOnlyDictionary<string, PackageNameRef>? names = null)
    {
        var watches = new SpineWatches(guardLoops);
        watches.Reach(program);
        List<string> modules = [];
        List<string> imports = [];
        List<string> slangImports = [];
        List<SpineComponent> components = [];
        List<SpineEvent> events = [];
        List<SpineRelation> relations = [];
        List<SpineTag> tags = [];
        List<SpinePrefab> prefabs = [];
        List<SpineInbox> inboxes = [];
        List<SpineOutbox> outboxes = [];
        List<SpineUniform> uniforms = [];
        List<SpineTexture> textures = [];
        List<SpineSurfacePool> surfacePools = [];
        List<SpineBufferPool> bufferPools = [];
        List<SpineDoll1System> doll1 = [];
        List<SpineGeometrySystem> geometry = [];
        List<SpineCornerSystem> corners = [];
        List<SpineFragmentSystem> fragments = [];
        List<SpineHelper> helpers = [];
        List<IReadOnlyDictionary<string, string>> worldCaps = [];
        List<string> sounds = [];
        List<string> scenes = [];
        HashSet<string> relationNames = [.. program.Items.OfType<RelationItem>().Select(rel => rel.Name)];

        foreach (XsFile file in program.Files)
        {
            string? fileModule = file.Items.OfType<ModuleItem>().FirstOrDefault()?.Name;
            foreach (Item item in file.Items)
            {
                switch (item)
                {
                    case ModuleItem mod:
                        modules.Add(mod.Name);
                        break;
                    case ImportItem imp:
                        imports.Add(imp.Module);
                        break;
                    case ComponentItem comp:
                        components.Add(ComponentField.Spine(comp, file, fileModule));
                        break;
                    case EventItem evt:
                        events.Add(new SpineEvent(evt.Name, evt.IsPublic, evt.Body.Of(file.Text), evt.Capacity, evt.Line, file.Label, fileModule,
                            ComponentField.BodyLine(evt.Body, file)) { EachClock = evt.AttributeList.Any(a => a.Name == "EachClock") });
                        break;
                    case RelationItem rel:
                        string relBody = rel.Body.Of(file.Text);
                        relations.Add(new SpineRelation(rel.Name, rel.IsPublic, relBody, rel.Key, RelationKeys.TypeOf(relBody, rel.Key) ?? "uint",
                            rel.Capacity, rel.Line, file.Label, fileModule, rel.AttributeList.Any(attribute => attribute.Name == "Saved"),
                            ComponentField.BodyLine(rel.Body, file)));
                        break;
                    case TagItem tag:
                        tags.Add(new SpineTag(tag.Name, tag.IsPublic, tag.Line, file.Label, fileModule, tag.AttributeList.Any(attribute => attribute.Name == "Saved"), tag.AttributeList.Any(attribute => attribute.Name == "CanSwitch")));
                        break;
                    case PrefabItemNumber prefab:
                        prefabs.Add(new SpinePrefab(prefab.Name, prefab.Line, file.Label, fileModule, prefab.Number, prefab.Span));
                        break;
                    case SoundItem sound:
                        // A sound is its number in the plan's list, which the host's bank plays it by.
                        helpers.Add(new SpineHelper(sound.Name, $"static const uint {sound.Name} = {sounds.Count}u;", sound.Line, file.Label));
                        sounds.Add(sound.File);
                        break;
                    case SceneItem scene:
                        // A scene declaration is its index in the plan's scene file list.
                        helpers.Add(new SpineHelper(scene.Name, $"static const uint {scene.Name} = {scenes.Count}u;", scene.Line, file.Label));
                        scenes.Add(scene.File);
                        break;
                    case StringItem literal:
                        helpers.Add(new SpineHelper(literal.Name, StringLowering.Helper(literal.Name, literal.Bytes), literal.Line, file.Label));
                        break;
                    case InboxItem inbox:
                        inboxes.Add(new SpineInbox(inbox.Name, inbox.Type, inbox.Size) { SourceLabel = file.Label });
                        break;
                    case OutboxItem outbox:
                        outboxes.Add(new SpineOutbox(outbox.Name, outbox.Type, outbox.Size, outbox.HostSized) { SourceLabel = file.Label, Line = outbox.Line });
                        break;
                    case UniformItem uniform:
                        SpineItemRules.CheckUniform(uniform, file.Label);
                        uniforms.Add(new SpineUniform(uniform.Name, uniform.Type, uniform.Attributes) { SourceLabel = file.Label });
                        break;
                    case ListItem or ImageItem or ResourceItem or QueryItem or BlockItem or TextureItem or UseItem:
                        SpineItemRules.Reject(item, file.Label);
                        break;
                    case WorldItem world:
                        worldCaps.Add(world.Caps);
                        break;
                    case PoolItem pool:
                        SpinePoolLowering.Add(pool, surfacePools, bufferPools, file.Label);
                        break;
                    case SystemItem sys:
                        SpineItemRules.CheckSystem(sys, file.Label, file.Text, relationNames);
                        AddSystem(sys, file, doll1, geometry, corners, fragments, helpers, watches, names);
                        break;
                    case SlangItem slang:
                        string text = watches.Code(slang.At.Of(file.Text), file, slang.At.Start);
                        if (SlangImport(text) is { } module)
                        {
                            if (!slangImports.Contains(module))
                                slangImports.Add(module);
                        }
                        else if (DroppedInitialiser(text))
                            throw new XsError(file.Label, slang.Line,
                                $"'{slang.Name}' is a module-level variable, a uniform whose initialiser is dropped; write 'static const'");
                        else
                            helpers.Add(new SpineHelper(slang.Name, text, slang.Line, file.Label));
                        break;
                }
            }
        }

        foreach (SpineComponent own in components)
            if (own.Name is DrawBounds.Rect or DynamicMesh.Name)
                throw new XsError(own.SourceLabel, own.Line, $"{own.Name} is built into the Spine; name this component something else");
        foreach (SpineTag own in tags)
            if (own.Name is DrawBounds.Fill)
                throw new XsError(own.SourceLabel, own.Line, $"{own.Name} is built into the Spine; name this tag something else");
        if (corners.Count > 0 || program.Files.Any(file => file.Text.Contains(DynamicMesh.Name, StringComparison.Ordinal)))
            components.Insert(0, DynamicMesh.Component);
        if (fragments.Count > 0 || program.Files.Any(file => file.Text.Contains(DrawBounds.Rect, StringComparison.Ordinal)))
            components.Insert(0, DrawBounds.RectComponent);
        if (fragments.Count > 0 || program.Files.Any(file => file.Text.Contains(DrawBounds.Fill, StringComparison.Ordinal)))
            tags.Insert(0, DrawBounds.FillTag);

        return new SpineIr(
            modules, imports, slangImports, components, tags, inboxes, outboxes, uniforms, textures,
            surfacePools, bufferPools, doll1, geometry, corners, fragments, helpers, WorldCaps: worldCaps)
        {
            LoopSites = watches.Loops ?? [],
            AssertSites = watches.Asserts ?? [],
            BoundsSites = watches.Bounds ?? [],
            Sounds = sounds,
            Scenes = scenes,
            Events = events,
            Relations = relations,
            Prefabs = [.. prefabs.OrderBy(p => p.Number)],
            Names = names ?? new Dictionary<string, PackageNameRef>(),
        };
    }

    private static void AddSystem(
        SystemItem sys,
        XsFile file,
        List<SpineDoll1System> doll1,
        List<SpineGeometrySystem> geometry,
        List<SpineCornerSystem> corners,
        List<SpineFragmentSystem> fragments,
        List<SpineHelper> helpers,
        SpineWatches watches,
        IReadOnlyDictionary<string, PackageNameRef>? names)
    {
        string bodyText = sys.Body.Of(file.Text);
        int start = sys.Body.Start;
        // Where the body starts, so the Slang it lowers to says the .xs file's line (SpineLines).
        int bodyLine = file.Text.AsSpan(0, start).Count('\n') + 1;
        if (sys.Domain is FragmentDomain or CornerDomain or MeshletDomain or PointGridDomain)
            bodyText = watches.Code(bodyText, file, start);
        if (sys.Domain is PointGridDomain grid)
        {
            (SpineHelper point, SpineGeometrySystem draw) = SpineGrids.Lower(sys, grid, bodyText, bodyLine, file.Label, names);
            helpers.Add(point);
            geometry.Add(draw);
            return;
        }
        if (sys.Domain is FragmentDomain frag)
        {
            List<SpineMergeTarget> merges = SpineFragmentLowering.Merges(sys, file.Text, file.Label);
            SpineStencilMode stencil = SpineFragmentLowering.Stencil(sys, file.Label);
            fragments.Add(new SpineFragmentSystem(
                sys.Name, sys.IsPublic, frag, sys.ReadsBackdrop, sys.Opaque, sys.OrderDepth,
                stencil, merges, bodyText, sys.Statements, sys.Line, file.Label, bodyLine));
        }
        else if (sys.Domain is CornerDomain corner)
        {
            corners.Add(new SpineCornerSystem(sys.Name, corner, bodyText, sys.Line, file.Label, bodyLine));
        }
        else if (sys.Domain is MeshletDomain meshlet)
        {
            geometry.Add(new SpineGeometrySystem(
                sys.Name, sys.IsPublic, meshlet, sys.Launch, sys.After, sys.When,
                bodyText, sys.Statements, sys.Line, file.Label, bodyLine));
        }
        else
        {
            (string body, List<SpineLocalList> lists) = LocalLists(sys.Name, bodyText);
            body = watches.Code(body, file, start, lists, sys.Checked);
            doll1.Add(new SpineDoll1System(
                sys.Name, sys.IsPublic, sys.Domain, sys.After, sys.Reads, sys.Writes,
                RepeatOf(sys.Repeat), sys.When, sys.LaunchedBy, body, sys.Statements, lists, sys.Line, file.Label, bodyLine));
        }
    }

    /// <summary>The round count's own runs past a literal: <c>repeat r &lt; n max 31</c>; 32 when the GPU's count has no bound.</summary>
    private const int UnboundedRounds = 32;

    private static SpineRepeat? RepeatOf(Repeat? repeat)
    {
        if (repeat is null)
            return null;
        string count = repeat.Count.Trim();
        int most = UnboundedRounds;
        int max = count.LastIndexOf(" max ", StringComparison.Ordinal);
        if (max >= 0 && int.TryParse(count[(max + 5)..].Trim(), out int bound))
        {
            most = bound;
            count = count[..max].Trim();
        }
        else if (int.TryParse(count, out int literal))
            most = literal;

        return new SpineRepeat(repeat.Round, count, Math.Max(1, most));
    }

    /// <summary>
    /// A module-level variable given a value (<c>uint table[2] = { 1u, 2u };</c>) but not <c>static</c> or <c>const</c>: Slang
    /// makes it a uniform and drops the value, so every read is zero.
    /// </summary>
    private static bool DroppedInitialiser(string text)
    {
        string t = text.Trim();
        if (t.StartsWith("public ", StringComparison.Ordinal))
            t = t[7..].TrimStart();
        if (t.Length == 0 || !char.IsLetter(t[0]) || !t.EndsWith(';')
            || t.Split(' ', 2)[0] is "static" or "const" or "struct" or "typedef" or "enum" or "interface" or "extension" or "groupshared" or "uniform")
            return false;
        int stop = t.IndexOfAny(['=', '(', '{']);
        return stop >= 0 && t[stop] == '=';
    }

    /// <summary><c>import xanadu.math;</c> as its module name; null for any other Slang.</summary>
    private static string? SlangImport(string text)
    {
        string t = text.Trim();
        if (!t.StartsWith("import ", StringComparison.Ordinal) || !t.EndsWith(';'))
            return null;
        return t[7..^1].Trim();
    }

    /// <summary>
    /// Pulls every top-level <c>list T name[capacity];</c> out of a system body (blanked, so lines stay put) and names
    /// it for the system.
    /// </summary>
    private static (string Body, List<SpineLocalList> Lists) LocalLists(string system, string body)
    {
        List<Token> tokens = Lexer.Read(body, system);
        List<SpineLocalList> lists = [];
        char[] text = body.ToCharArray();
        int depth = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            Token t = tokens[k];
            if (t.Is("{")) depth++;
            else if (t.Is("}")) depth--;
            // Depth 0: the body comes without its braces.
            if (depth != 0 || !t.Is("list") || k + 5 >= tokens.Count || !tokens[k + 1].IsWord)
                continue;
            int at = k + 1;
            int typeEnd = at + 1;
            if (tokens[typeEnd].Is("<"))
            {
                while (typeEnd < tokens.Count && !tokens[typeEnd].Is(">"))
                    typeEnd++;
                typeEnd++;
            }

            if (typeEnd + 2 >= tokens.Count || !tokens[typeEnd].IsWord || !tokens[typeEnd + 1].Is("["))
                continue;
            int close = typeEnd + 2;
            while (close < tokens.Count && !tokens[close].Is("]"))
                close++;
            if (close + 1 >= tokens.Count || !tokens[close + 1].Is(";"))
                continue;

            string type = body[tokens[at].Start..tokens[typeEnd - 1].End];
            string capacity = body[tokens[typeEnd + 2].Start..tokens[close].Start].Trim();
            lists.Add(new SpineLocalList(system, tokens[typeEnd].Text, type, capacity));
            for (int c = t.Start; c < tokens[close + 1].End; c++)
                if (text[c] != '\n')
                    text[c] = ' ';
            k = close + 1;
        }

        return (new string(text), lists);
    }

}
