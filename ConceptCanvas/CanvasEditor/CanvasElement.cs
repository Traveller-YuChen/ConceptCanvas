using System.IO;
using System.Text.Json.Serialization;

namespace ConceptCanvas.CanvasEditor;

[JsonConverter(typeof(JsonStringEnumConverter<ElementType>))]
public enum ElementType { Concept, Image, Table }

public readonly record struct ElementKey([property: JsonRequired] ElementType Type, Guid Id) : IComparable<ElementKey>
{
    public int CompareTo(ElementKey other) =>
        Type == other.Type ? Id.CompareTo(other.Id) : Type.CompareTo(other.Type);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
[JsonDerivedType(typeof(CanvasBlockItem), "Concept")]
[JsonDerivedType(typeof(CanvasImage), "Image")]
[JsonDerivedType(typeof(CanvasTable), "Table")]
public abstract class CanvasElement
{
    [JsonRequired] public Guid Id { get; init; } = Guid.NewGuid();
    [JsonRequired] public double X { get; set; }
    [JsonRequired] public double Y { get; set; }
    internal abstract ElementType Type { get; }
    [JsonIgnore] public ElementKey Key => new(Type, Id);
    internal abstract string Caption { get; }
    internal abstract bool ValidContent { get; }

    internal void Validate()
    {
        if (Id == Guid.Empty || !double.IsFinite(X) || !double.IsFinite(Y) || !ValidContent)
            throw new InvalidDataException("画布元素的标识、坐标或内容无效。");
    }
}

public sealed class CanvasImage : CanvasElement
{
    internal override ElementType Type => ElementType.Image;
    public Guid ResourceId { get; init; }
    public double Width { get; set; }
    public double Height { get; set; }
    internal override string Caption => "图片";
    internal override bool ValidContent => ResourceId != Guid.Empty && Width > 0 && Height > 0 &&
        Math.Max(Width, Height) is >= 48 and <= 1024;
}
