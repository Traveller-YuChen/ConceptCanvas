namespace ConceptCanvas.Workspace
{
    public sealed class PageOpenOptions
    {
        public string? DisplayName { get; set; }
        internal HashSet<string>? ReservedTextPaths { get; set; }
        public string? TextPrefix { get; set; }
        public string TextExtension { get; set; } = ".md";
        public string? SourceFilePath { get; set; }
    }
}

