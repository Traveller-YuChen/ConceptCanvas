namespace ConceptCanvas.TextEditor;

// Offsets use the editor's UTF-16 coordinates. Soft wrapping never changes a line number.
public sealed class TextLineBuffer
{
    private readonly List<int> _starts = new() { 0 };

    public TextLineBuffer(string text) => Replace(0, 0, text, text.Length);

    public int Count => _starts.Count;
    public int Start(int line) => _starts[line];

    public int LineAt(int offset)
    {
        int index = _starts.BinarySearch(offset);
        return index >= 0 ? index : ~index - 1;
    }

    public void Replace(int start, int removed, string current, int added)
    {
        // Include both neighbours: editing between CR and LF can join or split a line break.
        int left = Math.Max(0, start - 1);
        int right = Math.Min(current.Length, start + added + 1);
        int delta = added - removed;
        int first = LineAt(left) + 1;
        int after = LineAt(right - delta) + 1;
        _starts.RemoveRange(first, after - first);

        if (delta != 0)
            for (int i = first; i < _starts.Count; i++) _starts[i] += delta;

        List<int>? starts = null;
        for (int i = left; i < right; i++)
        {
            if (current[i] == '\n' ||
                (current[i] == '\r' && (i + 1 == current.Length || current[i + 1] != '\n')))
                (starts ??= new()).Add(i + 1);
        }
        if (starts != null) _starts.InsertRange(first, starts);
    }
}
