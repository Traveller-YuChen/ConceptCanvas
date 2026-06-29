namespace ConceptCanvas.Domain.Pages.Models
{
    public sealed class CanvasBlockItem
    {
        public string Name { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public string ColorHex { get; set; } = "#6AA2FF";
    }
}

