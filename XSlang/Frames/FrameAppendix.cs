namespace XSlang.Frames;

/// <summary>Generated text after a module's own: item spans point into the whole.</summary>
internal sealed class FrameAppendix(string original)
{
    private readonly System.Text.StringBuilder _text = new(original + "\n");

    public string Text => _text.ToString();

    public Span Add(string text)
    {
        int start = _text.Length;
        _text.Append(text).Append('\n');
        return new Span(start, start + text.Length);
    }
}
