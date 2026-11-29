// A row's children worked through (Docs/shaders.md §21 "Systems"), by the one thread a [System(…, parents)] gives the
// row. Each takes what to do per child as a small struct, the way a comparer is passed in C#:
// `sumOverChildren(parent, RoomAlong(stack))`.

/// A number per child, for sums and maxima.
interface IPerChild
{
    float value(Row child);
}

/// Something done to each child, in no order.
interface IEachChild
{
    void visit(Row child);
}

/// Something done to each child in order, told how much the children before it took.
interface IInOrder
{
    /// How much this child takes, for the ones after it.
    float length(Row child);

    void visit(Row child, float before);
}

/// `per`'s value summed over the parent's children.
float sumOverChildren<P : IPerChild>(Row parent, P per)
{
    float sum = 0;
    foreach (Row child in parent)
        sum += per.value(child);
    return sum;
}

/// The most of `per`'s value over the parent's children; 0 for none.
float mostOverChildren<P : IPerChild>(Row parent, P per)
{
    float most = 0;
    foreach (Row child in parent)
        most = max(most, per.value(child));
    return most;
}

/// `per` done to every child.
void eachChild<P : IEachChild>(Row parent, P per)
{
    foreach (Row child in parent)
        per.visit(child);
}

/// `per` done to every child in order, each told the lengths of the ones before it added up.
void inOrder<P : IInOrder>(Row parent, P per)
{
    float before = 0;
    foreach (Row child in parent)
    {
        float length = per.length(child);
        per.visit(child, before);
        before += length;
    }
}
