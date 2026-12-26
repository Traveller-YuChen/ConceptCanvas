namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasBlockItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "新概念";
    public string Body { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
}
