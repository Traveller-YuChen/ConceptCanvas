namespace ConceptCanvas.TextEditor;

public interface ITextPageContent
{
    string Content { get; }
    TextLineBuffer Lines { get; }
    void ReplaceText(int start, int removed, string current, int added);
}
