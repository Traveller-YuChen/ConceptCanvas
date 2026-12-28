namespace ConceptCanvas.ResourceManagement;

internal sealed class ResourceNavigation
{
    private readonly List<string> _back = [], _forward = [];
    internal bool CanGoBack => _back.Count > 0;
    internal bool CanGoForward => _forward.Count > 0;
    internal string[] Backward => _back.ToArray();
    internal string[] Forward => _forward.ToArray();

    internal void Reset() { _back.Clear(); _forward.Clear(); }
    internal void Restore(string[] back, string[] forward)
    {
        Reset();
        _back.AddRange(back);
        _forward.AddRange(forward);
    }

    internal void Visit(string previous)
    {
        _back.Add(previous);
        _forward.Clear();
    }

    internal string? Move(string location, bool forward, Func<string, bool> exists)
    {
        var from = forward ? _forward : _back;
        var to = forward ? _back : _forward;
        while (from.Count > 0)
        {
            string path = from[^1];
            from.RemoveAt(from.Count - 1);
            if (!exists(path)) continue;
            to.Add(location);
            return path;
        }
        return null;
    }
}
