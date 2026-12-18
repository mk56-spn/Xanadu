using System.Collections.Generic;

namespace Xanadu.Serialisation.Scenes;

/// <summary>
/// A scene file's contents (<c>.xscene</c>): the scene's id and its entities in file order, their local ids the
/// positions in <see cref="Entities"/> plus one. A link target or a parent is a local id (0: none), so a scene carries
/// its own small ids and can be instanced anywhere.
/// </summary>
public sealed record SceneDocument(uint SceneId, IReadOnlyList<SceneEntity> Entities);

/// <summary>One saved entity: its tree parent (local id, 0 none) and sibling index, its saved components, tags and relations.</summary>
public sealed record SceneEntity(uint ParentLocal, uint ChildIndex, IReadOnlyList<SceneComponentData> Components,
    IReadOnlyList<string> Tags, IReadOnlyList<SceneRelationData> Relations);

/// <summary>A saved component: its name and its saved fields, by field name and type.</summary>
public sealed record SceneComponentData(string Name, IReadOnlyList<SceneFieldData> Fields);

/// <summary>A saved relation row: its type's name and its value's fields (its key among them).</summary>
public sealed record SceneRelationData(string Name, IReadOnlyList<SceneFieldData> Fields);

/// <summary>
/// One saved field: its name, its type (<c>uint</c>, <c>int</c>, <c>float</c>, their 2..4 vectors, <c>bool</c> or
/// <c>Entity</c>, whose one word is a local id) and its value's words in scalar layout.
/// </summary>
public sealed record SceneFieldData(string Name, string Type, uint[] Words);
