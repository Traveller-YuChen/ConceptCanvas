namespace ConceptCanvas.Domain.Pages.Models
{
    public sealed class PageOpenOptions
    {
        public string? DisplayName { get; set; }
        public string? TextPrefix { get; set; }
        public string TextExtension { get; set; } = ".txt";
        public string? SourceFilePath { get; set; }
    }
}

