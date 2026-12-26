namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasEdge(CanvasBlockItem from, CanvasBlockItem to, string label)
{
    public CanvasBlockItem From { get; } = from;
    public CanvasBlockItem To { get; } = to;
    public string Label { get; internal set; } = label;
    public bool Touches(CanvasBlockItem node) => From == node || To == node;
}
