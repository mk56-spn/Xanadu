namespace XSlang.Frames;

/// <summary>Checks whether a variable's declared type exposes a named member, so <c>alias.member</c> stays a member access when shadowed.</summary>
internal static class AliasMembers
{
    public static bool IsKnownType(FrameProgram program, FrameModule module, string varType)
    {
        if (varType.EndsWith("[]", StringComparison.Ordinal))
            return true;
        string raw = varType.TrimEnd('*');
        return raw == "Entity" || FrameTypes.BuiltIn(raw) is not null || program.Type(module, raw) is not null;
    }

    public static bool HasMember(FrameProgram program, FrameModule module, string varType, string member)
    {
        if (varType.EndsWith("[]", StringComparison.Ordinal))
            return member == "count";
        string raw = varType.TrimEnd('*');
        if (raw == "Entity")
            return member is "id" or "gen";
        if (FrameTypes.BuiltIn(raw) == TypeKind.Scalar)
            return IsSwizzle(member);
        if (program.Type(module, raw) is not { } type)
            return false;
        return type.Kind switch
        {
            TypeKind.Singleton => FrameSingletons.Fields(program, type).Any(f => f.Name == member)
                || FrameSingletons.IsEntity(type) && (member is "id" or "gen" || FrameSingletons.Part(program, type, member) is not null),
            TypeKind.Prefab => FramePrefabs.Parts(program, type).Any(p => TypeHasMember(program, p.Type, member)),
            _ => TypeHasMember(program, type, member),
        };
    }

    private static bool TypeHasMember(FrameProgram program, FrameType type, string member)
    {
        if (type.Item is null)
            return false;
        string text = program.ModuleOf(type).File.Text;
        Span body = type.Item switch
        {
            ComponentItem c => c.Body,
            EventItem e => e.Body,
            RelationItem r => r.Body,
            _ => type.Item.At,
        };
        List<Token> tokens = Lexer.Read(body.Of(text), "member", []);
        int open = type.Item is SlangItem ? tokens.FindIndex(t => t.Is("{")) + 1 : 0;
        int depth = 0;
        for (int k = open; k < tokens.Count; k++)
        {
            Token t = tokens[k];
            if (t.Is("{") || t.Is("(") || t.Is("[")) depth++;
            else if (t.Is("}") || t.Is(")") || t.Is("]")) depth = Math.Max(0, depth - 1);
            if (depth == 0 && t.IsWord && t.Text == member && k + 1 < tokens.Count
                && (tokens[k + 1].Is(";") || tokens[k + 1].Is("=") || tokens[k + 1].Is(",") || tokens[k + 1].Is("[") || tokens[k + 1].Is("(")))
                return true;
        }
        return false;
    }

    private static bool IsSwizzle(string s) =>
        s.Length is >= 1 and <= 4 && (s.All(c => c is 'x' or 'y' or 'z' or 'w') || s.All(c => c is 'r' or 'g' or 'b' or 'a'));
}
