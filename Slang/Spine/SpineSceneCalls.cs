using System;
using System.Collections.Generic;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The author-level scene intrinsics in a system body: <c>sceneSave(file, sceneId)</c>,
/// <c>sceneLoad(file, sceneId)</c> and <c>sceneInstance(file, sceneId, parent)</c>, lowered to the scene step's ask
/// helpers (<see cref="SpineSceneHeader"/>'s <c>_spineSceneRequest*</c>). A scene file is a <c>scene Name = "path";</c>
/// declaration's name (its constant index), the parent an <c>Entity</c>.
/// </summary>
internal static class SpineSceneCalls
{
    public static bool TryLower(IReadOnlyList<XsToken> tokens, int k, string body, bool otherStage, string? label, int startLine,
        out string lowered, out int end)
    {
        lowered = "";
        end = k;
        XsToken tok = tokens[k];
        if (tok.Text is not ("sceneSave" or "sceneLoad" or "sceneInstance") || k + 1 >= tokens.Count || !tokens[k + 1].Is("("))
            return false;
        int close = Close(tokens, k + 1);
        if (close >= tokens.Count)
            throw new XsError(label ?? "<spine>", SpineLines.At(tok, startLine), $"{tok.Text}: a call needs its closing parenthesis");
        if (otherStage)
            throw new XsError(label ?? "<spine>", SpineLines.At(tok, startLine), $"{tok.Text}: asking for a scene is a Doll 1 compute system's, not a fragment, geometry or corner system's");
        string args = body[tokens[k + 1].End..tokens[close].Start].Trim();
        List<string> parts = Split(args);
        int want = tok.Text == "sceneInstance" ? 3 : 2;
        if (parts.Count != want)
            throw new XsError(label ?? "<spine>", SpineLines.At(tok, startLine), tok.Text switch
            {
                "sceneSave" => "sceneSave takes a scene file and a scene id: sceneSave(file, sceneId)",
                "sceneLoad" => "sceneLoad takes a scene file and a scene id: sceneLoad(file, sceneId)",
                _ => "sceneInstance takes a scene file, a scene id and a parent entity: sceneInstance(file, sceneId, parent)",
            });
        lowered = tok.Text switch
        {
            "sceneSave" => $"_spineSceneRequestSave({parts[0]}, {parts[1]})",
            "sceneLoad" => $"_spineSceneRequestLoad({parts[0]}, {parts[1]})",
            _ => $"_spineSceneRequestInstance({parts[0]}, {parts[1]}, ({parts[2]}).id)",
        };
        end = close;
        return true;
    }

    private static int Close(IReadOnlyList<XsToken> tokens, int open)
    {
        int depth = 0;
        for (int i = open; i < tokens.Count; i++)
        {
            if (tokens[i].Is("(")) depth++;
            else if (tokens[i].Is(")") && --depth == 0)
                return i;
        }
        return tokens.Count;
    }

    private static List<string> Split(string args)
    {
        List<string> parts = [];
        int depth = 0, start = 0;
        for (int i = 0; i < args.Length; i++)
        {
            char c = args[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(args[start..i].Trim());
                start = i + 1;
            }
        }
        if (start < args.Length || parts.Count > 0)
            parts.Add(args[start..].Trim());
        return parts;
    }
}
