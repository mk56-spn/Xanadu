namespace XSlang.Frames;

/// <summary>A prefab, or a singleton built as one, lowered: its number and how many numbers from it on are built on it.</summary>
internal sealed record PrefabItemNumber(Span At, int Line, string Name, int Number, int Span) : Item(At, Line);

/// <summary>
/// The prefabs numbered from 1 in tree order: each before what is built on it, and that before the next. So a prefab and
/// everything built on it are numbers in a row, and whether an entity was made from one is one comparison.
/// </summary>
internal static class FramePrefabNumbers
{
    /// <summary>Every prefab and singleton built as one, by the item that declares it. One built on itself has no place in the tree (<see cref="FramePrefabs.Check(FrameProgram)"/> reports it).</summary>
    public static IReadOnlyDictionary<Item, PrefabItemNumber> Of(FrameProgram program)
    {
        List<(Item Item, FrameType Type)> roots = [];
        Dictionary<Item, List<(Item Item, FrameType Type)>> built = new(ReferenceEqualityComparer.Instance);
        foreach (FrameModule module in program.Modules)
            foreach (Item item in module.File.Items)
            {
                if (item is not (PrefabItem or SingletonItem { Fields.Count: 0 }) || program.Type(module, FrameTypes.Name(item, "")!) is not { } type)
                    continue;
                if (FramePrefabs.Base(program, type) is not { Item: { } on })
                    roots.Add((item, type));
                else if (built.TryGetValue(on, out List<(Item, FrameType)>? others))
                    others.Add((item, type));
                else
                    built[on] = [(item, type)];
            }

        Dictionary<Item, PrefabItemNumber> numbers = new(ReferenceEqualityComparer.Instance);
        int next = 1;
        foreach ((Item item, FrameType type) in roots)
            Give(item, type);
        return numbers;

        void Give(Item item, FrameType type)
        {
            int number = next++;
            foreach ((Item own, FrameType on) in built.GetValueOrDefault(item) ?? [])
                Give(own, on);
            numbers[item] = new PrefabItemNumber(item.At, item.Line, FrameTypes.Name(item, "")!, number, next - number) { Exported = item.Exported };
        }
    }
}
