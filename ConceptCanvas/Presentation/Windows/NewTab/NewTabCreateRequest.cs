namespace ConceptCanvas.Presentation.Windows
{
    public sealed class NewTabCreateRequest
    {
        public string Title { get; set; } = string.Empty;
        public string? TextPrefix { get; set; }
        public string TextExtension { get; set; } = ".txt";
    }
}

