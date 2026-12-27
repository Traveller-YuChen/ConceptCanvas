namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasEdge(CanvasElement from, CanvasElement to, string label)
{
    public CanvasElement From { get; } = from;
    public CanvasElement To { get; } = to;
    public string Label { get; internal set; } = label;
    public bool Touches(CanvasElement node) => From == node || To == node;
}
