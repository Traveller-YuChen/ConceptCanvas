using ConceptCanvas.Workspace;

namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasEdge(CanvasElement from, CanvasElement to, string label)
{
    public CanvasElement From { get; } = from;
    public CanvasElement To { get; } = to;
    public string Label { get; internal set; } = label;
    // 仅用于核对从磁盘搜索后才打开的画布，不写入文件。
    internal (DocumentVersion Version, int Index)? Origin { get; set; }
    public bool Touches(CanvasElement node) => From == node || To == node;
}

internal sealed record EdgeSearchTarget(ElementKey From, ElementKey To, string Label,
    int Number, int Count, WeakReference<CanvasEdge>? Live, (DocumentVersion Version, int Index)? Origin)
{
    internal CanvasEdge? Resolve(IEnumerable<CanvasEdge> edges)
    {
        int seen = 0;
        CanvasEdge? match = null;
        foreach (var edge in edges)
        {
            if (edge.From.Key != From || edge.To.Key != To || edge.Label != Label) continue;
            if (++seen == Number) match = edge;
        }
        if (seen != Count || match == null) return null;
        if (Live != null) return Live.TryGetTarget(out var original) && match == original ? match : null;
        return Origin != null && match.Origin == Origin ? match : null;
    }
}
