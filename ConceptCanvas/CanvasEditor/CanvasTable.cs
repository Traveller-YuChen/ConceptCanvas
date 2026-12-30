namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasTable : CanvasElement
{
    internal override ElementType Type => ElementType.Table;
    public required double[] ColumnWidths { get; set; }
    public required double[] RowHeights { get; set; }
    public required string[][] Cells { get; set; }
    internal override string Caption => "表格";
    internal override bool ValidContent =>
        ColumnWidths is { Length: >= 1 and <= 12 } && RowHeights is { Length: >= 1 and <= 30 } &&
        ColumnWidths.Length * RowHeights.Length <= 200 &&
        ColumnWidths.All(w => w > 0) && RowHeights.All(h => h > 0) &&
        ColumnWidths.Sum() <= 1600 && RowHeights.Sum() <= 1600 &&
        Cells != null && Cells.Length == RowHeights.Length &&
        Cells.All(row => row != null && row.Length == ColumnWidths.Length &&
                         row.All(value => value is { Length: <= 500 }));

    internal static CanvasTable Blank(int rows = 3, int columns = 3) => new()
    {
        ColumnWidths = Enumerable.Repeat(112d, columns).ToArray(),
        RowHeights = Enumerable.Repeat(40d, rows).ToArray(),
        Cells = Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat("", columns).ToArray()).ToArray()
    };

    internal CanvasTable Copy() => new()
    {
        ColumnWidths = [.. ColumnWidths], RowHeights = [.. RowHeights],
        Cells = Cells.Select(row => row.ToArray()).ToArray()
    };

    // Validate a complete replacement before changing any of the live arrays.
    private bool Replace(CanvasTable next)
    {
        if (!next.ValidContent) return false;
        ColumnWidths = next.ColumnWidths;
        RowHeights = next.RowHeights;
        Cells = next.Cells;
        return true;
    }

    internal bool AppendBoth()
    {
        // Validate both dimensions before publishing either change.
        var next = Copy();
        return next.ChangeAxis(true, ColumnWidths.Length, true) &&
               next.ChangeAxis(false, RowHeights.Length, true) && Replace(next);
    }

    internal bool ChangeAxis(bool column, int index, bool insert)
    {
        var next = Copy();
        var sizes = (column ? next.ColumnWidths : next.RowHeights).ToList();
        if (index < 0 || index > sizes.Count || (!insert && (sizes.Count == 1 || index == sizes.Count))) return false;
        if (insert) sizes.Insert(index, column ? 112 : 40);
        else sizes.RemoveAt(index);
        if (column)
        {
            next.ColumnWidths = sizes.ToArray();
            for (int r = 0; r < next.Cells.Length; r++)
            {
                var cells = next.Cells[r].ToList();
                if (insert) cells.Insert(index, "");
                else cells.RemoveAt(index);
                next.Cells[r] = cells.ToArray();
            }
        }
        else
        {
            next.RowHeights = sizes.ToArray();
            var rows = next.Cells.ToList();
            if (insert) rows.Insert(index, Enumerable.Repeat("", ColumnWidths.Length).ToArray());
            else rows.RemoveAt(index);
            next.Cells = rows.ToArray();
        }
        return Replace(next);
    }

    internal bool Resize(bool column, int index, double length)
    {
        var sizes = column ? ColumnWidths : RowHeights;
        double max = 1600 - sizes.Sum() + sizes[index];
        double value = Math.Clamp(Math.Round(length), Math.Min(column ? 42 : 26, max), max);
        if (sizes[index] == value) return false;
        sizes[index] = value;
        return true;
    }

    internal bool Paste(int row, int column, string text) => Paste(row, column, text, false, out _);

    internal bool Paste(int row, int column, string text, bool single, out bool changed)
    {
        changed = false;
        if (row < 0 || column < 0 || row >= Cells.Length || column >= ColumnWidths.Length) return false;
        if (single)
        {
            if (text.Length > 500) return false;
            changed = Cells[row][column] != text;
            if (changed) Cells[row][column] = text;
            return true;
        }
        if (text.Length > 210000) return false;
        var rows = new List<List<string>>();
        var cells = new List<string>();
        var field = new System.Text.StringBuilder();
        bool quoted = false;
        text = text.ReplaceLineEndings("\n");
        for (int n = 0; n <= text.Length; n++)
        {
            char ch = n == text.Length ? '\n' : text[n];
            if (ch == '"' && (quoted || field.Length == 0))
            {
                if (quoted && n + 1 < text.Length && text[n + 1] == '"') { field.Append('"'); n++; }
                else quoted = !quoted;
            }
            else if (!quoted && ch is '\t' or '\n')
            {
                if (n == text.Length && n > 0 && text[n - 1] == '\n') break;
                if (field.Length > 500 || column + cells.Count >= 12) return false;
                cells.Add(field.ToString());
                field.Clear();
                if (ch == '\n')
                {
                    if (row + rows.Count >= 30) return false;
                    rows.Add(cells);
                    cells = new();
                }
            }
            else field.Append(ch);
        }
        if (quoted || rows.Count == 0) return false;
        int h = Math.Max(Cells.Length, row + rows.Count);
        int w = Math.Max(ColumnWidths.Length, column + rows.Max(line => line.Count));
        if (h * w > 200) return false;
        if (h == Cells.Length && w == ColumnWidths.Length)
        {
            bool same = true;
            for (int r = 0; r < rows.Count && same; r++)
                for (int c = 0; c < rows[r].Count; c++)
                    if (Cells[row + r][column + c] != rows[r][c]) { same = false; break; }
            if (same) return true;
        }
        var next = Blank(h, w);
        ColumnWidths.CopyTo(next.ColumnWidths, 0);
        RowHeights.CopyTo(next.RowHeights, 0);
        for (int r = 0; r < Cells.Length; r++) Cells[r].CopyTo(next.Cells[r], 0);
        for (int r = 0; r < rows.Count; r++) rows[r].CopyTo(next.Cells[row + r], column);
        changed = Replace(next);
        return changed;
    }
}
