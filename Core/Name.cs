using Friflo.Engine.ECS;

namespace Xanadu.Core;

/// <summary>What a thing is called where it comes from (a list in the code, a bone, a file); indexed, so a name finds its entities.</summary>
public struct Name(string value) : IIndexedComponent<string>
{
    public string Value = value;

    public readonly string GetIndexedValue() => Value;
}
