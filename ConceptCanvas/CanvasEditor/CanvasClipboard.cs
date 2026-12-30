using System.IO;
using System.Windows;

namespace ConceptCanvas.CanvasEditor;

// Whole tables stay in this process. A cell also travels as ordinary Unicode text.
// Keeping the marker in the same data object prevents stale internal pastes after external copies.
internal static class CanvasClipboard
{
    private const string CellFormat = "ConceptCanvas.TableCell.v1";
    private static CanvasTable? _table;

    internal static void CopyTable(CanvasTable table) => _table = table.Copy();
    internal static CanvasTable? TableCopy() => _table?.Copy();

    internal static void MarkCell(IDataObject data) =>
        data.SetData(CellFormat, new MemoryStream(new byte[] { 1 }), false);

    internal static DataObject CellData(string value)
    {
        var data = new DataObject();
        data.SetText(value, TextDataFormat.UnicodeText);
        MarkCell(data);
        return data;
    }

    internal static bool ReadText(IDataObject? data, out string text, out bool single)
    {
        text = "";
        single = false;
        if (data?.GetData(DataFormats.UnicodeText, true) is not string value) return false;
        // Never deserialize a custom payload supplied by an external program.
        single = data.GetDataPresent(CellFormat, false);
        text = value;
        return true;
    }
}
