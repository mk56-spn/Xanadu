namespace XSlang.Compiler;

/// <summary>
/// Front-end entry point for the 3-Doll Matryoshka Spine compiler:
/// runs <see cref="Analysis.Compile"/> (Lex -&gt; Parse -&gt; Bodies -&gt; Resolve -&gt; Lint, skipping editor Fade/Paint)
/// and lowers the validated AST directly into <see cref="SpineIr"/>.
/// </summary>
public static class SpineCompiler
{
    public static CompileResult CompileFrontEnd(IEnumerable<(string Label, string Text)> files)
    {
        Analysis analysis = Analysis.Compile(files);
        if (analysis.HasErrors)
            return CompileResult.Fail(analysis.Problems);
        return CompileResult.Ok(SpineIrBuilder.Build(analysis.Program));
    }
}

/// <summary>Lowers a validated <see cref="XsProgram"/> directly into <see cref="SpineIr"/> without regex passes.</summary>
public static class SpineIrBuilder
{
    public static SpineIr Build(XsProgram program)
    {
        List<string> modules = [];
        List<string> imports = [];
        List<SpineComponent> components = [];
        List<SpineTag> tags = [];
        List<SpineInbox> inboxes = [];
        List<SpineOutbox> outboxes = [];
        List<SpineUniform> uniforms = [];
        List<SpineTexture> textures = [];
        List<SpineSurfacePool> surfacePools = [];
        List<SpineBufferPool> bufferPools = [];
        List<SpineDoll1System> doll1 = [];
        List<SpineGeometrySystem> geometry = [];
        List<SpineFragmentSystem> fragments = [];
        List<SpineHelper> helpers = [];

        foreach (XsFile file in program.Files)
        {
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
                        components.Add(new SpineComponent(comp.Name, comp.IsPublic, comp.Body.Of(file.Text), comp.Line, file.Label));
                        break;
                    case TagItem tag:
                        tags.Add(new SpineTag(tag.Name, tag.IsPublic, tag.Line, file.Label));
                        break;
                    case InboxItem inbox:
                        inboxes.Add(new SpineInbox(inbox.Name, inbox.Type, inbox.Size));
                        break;
                    case OutboxItem outbox:
                        outboxes.Add(new SpineOutbox(outbox.Name, outbox.Type, outbox.Size, outbox.HostSized));
                        break;
                    case UniformItem uniform:
                        uniforms.Add(new SpineUniform(uniform.Name, uniform.Type, uniform.Attributes));
                        break;
                    case TextureItem tex:
                        textures.Add(new SpineTexture(tex.Name, tex.Layers));
                        break;
                    case PoolItem pool:
                        AddPool(pool, surfacePools, bufferPools);
                        break;
                    case SystemItem sys:
                        AddSystem(sys, file, doll1, geometry, fragments);
                        break;
                    case SlangItem slang:
                        helpers.Add(new SpineHelper(slang.Name, slang.At.Of(file.Text), slang.Line, file.Label));
                        break;
                }
            }
        }

        return new SpineIr(
            modules, imports, components, tags, inboxes, outboxes, uniforms, textures,
            surfacePools, bufferPools, doll1, geometry, fragments, helpers);
    }

    private static void AddPool(PoolItem pool, List<SpineSurfacePool> surfaces, List<SpineBufferPool> buffers)
    {
        int count = int.TryParse(pool.Count.Trim(), out int c) ? Math.Max(1, c) : 1;
        PoolLife life = pool.Options.TryGetValue("life", out string? lifeStr) && lifeStr.Trim() == "multi_frame"
            ? PoolLife.MultiFrame
            : PoolLife.OneFrame;
        bool history = ParseBool(pool.Options, "history");
        bool cached = ParseBool(pool.Options, "cached");

        if (pool.Kind == PoolKind.Surface)
        {
            string format = pool.Options.TryGetValue("format", out string? fmt) ? fmt.Trim() : "rgba16f";
            int mips = pool.Options.TryGetValue("mips", out string? mStr) && int.TryParse(mStr.Trim(), out int m) ? Math.Max(1, m) : 1;
            bool depthStencil = ParseBool(pool.Options, "depthStencil");
            (int width, int height, bool screenSized) = ParseSize(pool.Options);
            surfaces.Add(new SpineSurfacePool(pool.Name, count, format, width, height, screenSized, mips, depthStencil, life, history, cached));
        }
        else
        {
            string elemType = pool.Options.TryGetValue("type", out string? t) ? t.Trim() : "float4";
            buffers.Add(new SpineBufferPool(pool.Name, count, elemType, life, history, cached));
        }
    }

    private static void AddSystem(
        SystemItem sys,
        XsFile file,
        List<SpineDoll1System> doll1,
        List<SpineGeometrySystem> geometry,
        List<SpineFragmentSystem> fragments)
    {
        string bodyText = sys.Body.Of(file.Text);
        if (sys.Domain is FragmentDomain frag)
        {
            List<SpineMergeTarget> merges = ExtractMerges(sys, file.Text);
            SpineStencilMode stencil = ExtractStencil(sys);
            fragments.Add(new SpineFragmentSystem(
                sys.Name, sys.IsPublic, frag, sys.ReadsBackdrop, sys.Opaque, sys.OrderDepth,
                stencil, merges, bodyText, sys.Statements, sys.Line, file.Label));
        }
        else if (sys.Domain is MeshletDomain meshlet)
        {
            geometry.Add(new SpineGeometrySystem(
                sys.Name, sys.IsPublic, meshlet, sys.Launch, sys.After, sys.When,
                bodyText, sys.Statements, sys.Line, file.Label));
        }
        else
        {
            doll1.Add(new SpineDoll1System(
                sys.Name, sys.IsPublic, sys.Domain, sys.After, sys.Reads, sys.Writes,
                sys.Repeat, sys.When, sys.LaunchedBy, bodyText, sys.Statements, sys.Line, file.Label));
        }
    }

    private static List<SpineMergeTarget> ExtractMerges(SystemItem sys, string text)
    {
        List<SpineMergeTarget> merges = [];
        int slot = 0;
        foreach (Statement stmt in sys.Statements)
        {
            if (stmt.Kind != StatementKind.Merge)
                continue;
            string raw = stmt.At.Of(text).Trim().TrimEnd(';');
            int intoIdx = raw.IndexOf(" into ", StringComparison.Ordinal);
            if (intoIdx < 0) continue;
            string rest = raw[(intoIdx + 6)..].Trim();
            MergeBlend blend = MergeBlend.Replace;
            int withIdx = rest.IndexOf(" with ", StringComparison.Ordinal);
            string target = withIdx >= 0 ? rest[..withIdx].Trim() : rest;
            if (withIdx >= 0)
            {
                string blendClause = rest[(withIdx + 6)..].Trim();
                if (blendClause.StartsWith("blend ", StringComparison.Ordinal))
                    blendClause = blendClause[6..].Trim();
                blend = blendClause switch
                {
                    "mix" => MergeBlend.Mix,
                    "premultiplied" => MergeBlend.Premultiplied,
                    "add" => MergeBlend.Add,
                    "multiply" => MergeBlend.Multiply,
                    "max" => MergeBlend.Max,
                    _ => MergeBlend.Replace,
                };
            }

            merges.Add(new SpineMergeTarget(target, blend, slot++));
        }

        return merges;
    }

    private static SpineStencilMode ExtractStencil(SystemItem sys) => sys.Stencil?.Trim() switch
    {
        "Volume" => SpineStencilMode.Volume,
        "Equal" => SpineStencilMode.Equal,
        "NotEqual" => SpineStencilMode.NotEqual,
        "Clear" => SpineStencilMode.Clear,
        _ => SpineStencilMode.None,
    };

    private static bool ParseBool(IReadOnlyDictionary<string, string> opts, string key) =>
        opts.TryGetValue(key, out string? v) && v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

    private static (int Width, int Height, bool ScreenSized) ParseSize(IReadOnlyDictionary<string, string> opts)
    {
        if (!opts.TryGetValue("size", out string? raw))
            return (0, 0, true);
        string s = raw.Trim();
        if (s == "screen")
            return (0, 0, true);
        s = s.Trim('(', ')');
        string[] parts = s.Split(',');
        if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out int w) && int.TryParse(parts[1].Trim(), out int h))
            return (w, h, false);
        return (0, 0, true);
    }
}
