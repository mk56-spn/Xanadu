using System.Collections.Generic;

namespace Xanadu.Host;

/// <summary>A stage's newest scene notices, kept until the IDE's bar takes them.</summary>
internal sealed class SceneNotices
{
    private const int Most = 64;

    private readonly List<SceneNotice> _notices = [];

    public void Add(IReadOnlyCollection<SceneNotice> notices)
    {
        _notices.AddRange(notices);
        if (_notices.Count > Most)
            _notices.RemoveRange(0, _notices.Count - Most);
    }

    public List<SceneNotice> Take()
    {
        List<SceneNotice> taken = [.. _notices];
        _notices.Clear();
        return taken;
    }

    public void Clear() => _notices.Clear();
}
