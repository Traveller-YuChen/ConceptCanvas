using System.Text.Json.Serialization;

namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasBlockItem : CanvasElement
{
    internal override ElementType Type => ElementType.Concept;
    [JsonRequired] public string Name { get; set; } = "新概念";
    [JsonRequired] public string Body { get; set; } = string.Empty;
    internal override string Caption => Name;
    internal override bool ValidContent => !string.IsNullOrWhiteSpace(Name) && Body != null;
}
