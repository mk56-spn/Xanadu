using System.Collections.Generic;

namespace Xanadu.Host;

/// <summary>One scene operation the host session queues or runs: a load (or instance) of a file's words, or a save of a scene id.</summary>
internal sealed class SceneHostOp
{
    public bool Save;
    public string File = "";
    public uint Number, Code, SceneId, ParentId, DocSceneId;
    public bool Main;
    public uint[] Words = [];
    public List<string> Warnings = [];
}
