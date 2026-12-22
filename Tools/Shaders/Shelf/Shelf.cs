using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;

namespace Xanadu.Tools.Shaders;

/// <summary>Finding the shelf's entities: the places, a stack by path, the open stack, every stack.</summary>
internal static class Shelf
{
    private static IShaderStackStore Store => ShaderStacks.Store;

    /// <summary>The entity holding <see cref="ShaderPlaces"/>.</summary>
    public static Entity Places(EntityStore store) => store.Query<ShaderPlaces>().EachEntity(new First(store)).Found;

    /// <summary>The stack at <paramref name="path"/>; null when the tool doesn't know one there.</summary>
    public static Entity Stack(EntityStore store, string? path)
    {
        if (path is null)
            return default;
        foreach (Entity found in store.ComponentIndex<Name, string>()[path])
        {
            if (found.Tags.Has<ShelvedStack>())
                return found;
        }
        return default;
    }

    /// <summary>
    /// The stacks <c>--open=</c> may mean: the one with that path or short name, else every one whose path ends in it
    /// (<c>marathon</c> for <c>Spine/ar_infinity/marathon</c>).
    /// </summary>
    public static List<Entity> Named(EntityStore store, string open)
    {
        List<Entity> stacks = All(store);
        Entity exact = stacks.Find(stack => PathOf(stack) == open || ShortName(stack) == open);
        return exact.IsNull ? stacks.FindAll(stack => PathOf(stack).EndsWith("/" + open, StringComparison.OrdinalIgnoreCase)) : [exact];
    }

    /// <summary>The open stack; null before the first is opened.</summary>
    public static Entity Open(EntityStore store) =>
        store.Query<Name>().AllTags(Tags.Get<ShelvedStack, Selected>()).EachEntity(new First(store)).Found;

    /// <summary>The stack's path.</summary>
    public static string PathOf(Entity stack) => stack.GetComponent<Name>().Value;

    /// <summary>A stack's short name for the grid: its path under the root, or its last part when it lives elsewhere (a doc shader).</summary>
    public static string ShortName(Entity stack) => ShortName(PathOf(stack));

    public static string ShortName(string path) =>
        path.StartsWith(Store.Root + "/", StringComparison.Ordinal) ? path[(Store.Root.Length + 1)..] : ShaderStacks.NameOf(path);

    /// <summary>The stack's files as they are now: its edits, else the folder's.</summary>
    public static IReadOnlyList<StackFile> FilesOf(Entity stack) =>
        StackFiles.Of(stack, FilesState.Edited) ?? Store.Read(PathOf(stack));

    /// <summary>Every stack (in no set order: opening or editing one moves it to another archetype).</summary>
    public static List<Entity> All(EntityStore store) => store.Query<Name>().AllTags(Tags.Get<ShelvedStack>()).EachEntity(new Every(store, [])).Found;

    /// <summary>The stacks at or under <paramref name="path"/>.</summary>
    public static List<Entity> Under(EntityStore store, string path) =>
        All(store).FindAll(stack => PathOf(stack) is var at && (at == path || at.StartsWith(path + "/", StringComparison.Ordinal)));

    /// <summary>The first entity met, whatever its component.</summary>
    private struct First(EntityStore store) : IEachEntity<ShaderPlaces>, IEachEntity<Name>
    {
        public Entity Found;

        public void Execute(ref ShaderPlaces places, int id) => Take(id);

        public void Execute(ref Name name, int id) => Take(id);

        private void Take(int id)
        {
            if (Found.IsNull)
                Found = store.GetEntityById(id);
        }
    }

    private readonly record struct Every(EntityStore Store, List<Entity> Found) : IEachEntity<Name>
    {
        public void Execute(ref Name name, int id) => Found.Add(Store.GetEntityById(id));
    }
}
