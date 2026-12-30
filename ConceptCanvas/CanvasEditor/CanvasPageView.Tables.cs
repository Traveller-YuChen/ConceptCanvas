using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private TableElementView? Table => _selected as TableElementView;
    private (bool column, int index, double size, Point start)? _divider;
    private readonly record struct CornerDrag(bool Left, bool Top, Point Start,
        double X, double Y, double Width, double Height);
    private CornerDrag? _corner;

    private void PlaceTable(CanvasTable model, Point? location = null)
    {
        if (_drag != null || RelationPanel.IsVisible || Camera.Matrix.M11 < TableInteractionScale) return;
        FinishEditing();
        Viewport.Focus();
        var center = location ?? Camera.Inverse!.Transform(ViewCenter);
        model.X = center.X - model.ColumnWidths.Sum() / 2 - 12;
        model.Y = center.Y - model.RowHeights.Sum() / 2 - 12;
        // Keep consecutively inserted tables accessible at the same camera position.
        var occupied = Page.Elements.OfType<CanvasTable>().Select(t => (t.X, t.Y)).ToHashSet();
        while (location == null && occupied.Contains((model.X, model.Y)))
        {
            model.X += 24 / Camera.Matrix.M11;
            model.Y += 24 / Camera.Matrix.M11;
        }
        Page.AddElement(model);
        SelectElement(AddCard(model));
    }

    private void UpdateTableTools()
    {
        bool enabled = Camera.Matrix.M11 >= TableInteractionScale && !RelationPanel.IsVisible;
        TableTool.IsEnabled = enabled;
        if (!enabled && IsPlacing && _tool == ElementType.Table) CancelPlacement();
        ElementTools.IsEnabled = !RelationPanel.IsVisible;
        TableTools.Visibility = Visibility.Collapsed;
        if (!enabled || Table is not { } table) return;
        var rect = Camera.TransformBounds(table.Bounds);
        Canvas.SetLeft(AddBoth, rect.Right + 3);
        Canvas.SetTop(AddBoth, rect.Bottom + 3);
        Canvas.SetLeft(AddColumn, rect.Right + 3);
        Canvas.SetTop(AddColumn, rect.Top + rect.Height / 2 - 11);
        Canvas.SetLeft(AddRow, rect.Left + rect.Width / 2 - 11);
        Canvas.SetTop(AddRow, rect.Bottom + 3);
        TableTools.Visibility = Visibility.Visible;
    }

    private void TableNotice(string message)
    {
        if (Importing) return;
        ImageStatus.Text = message;
        ImageStatus.ToolTip = message;
        ImageNotice.Visibility = Visibility.Visible;
    }

    private void AppendAxis(object sender, RoutedEventArgs e)
    {
        if (Table is not { } table) return;
        bool column = sender == AddColumn;
        ChangeAxis(table, column, column ? table.Model.ColumnWidths.Length : table.Model.Cells.Length,
            true, both: sender == AddBoth);
    }

    private void ChangeAxis(TableElementView table, bool column, int index, bool insert, bool both = false)
    {
        if (table != Table || MoveOnly(table) || _drag != null || RelationPanel.IsVisible) return;
        Viewport.Focus();
        table.Exit();
        var before = table.Model.Copy();
        if (both ? table.Model.AppendBoth() : table.Model.ChangeAxis(column, index, insert))
        {
            table.Rebuild();
            string label = both ? "追加行列" : (insert ? "插入" : "删除") + $"第 {index + 1}" + (column ? " 列" : " 行");
            RecordTableChange(table.Model, before, label);
        }
        else TableNotice("至少保留一行一列。上限为 30 行、12 列、200 格，宽高各 1600。");
        UpdateElementCount();
    }

    private void TableMenu(TableElementView table, Point p)
    {
        if (MoveOnly(table) || _drag != null) return;
        FinishEditing();
        Viewport.Focus();
        SelectElement(table);
        var (row, col) = table.CellAt(p);
        var menu = table.CreateMenu();
        void Separate() => menu.Items.Add(new Separator { Style = (Style)FindResource("TableMenuSeparator") });
        void Add(string name, Action action, bool enabled = true)
        {
            var item = table.MenuAction(name);
            item.IsEnabled = enabled;
            item.Click += (_, _) => { if (Table == table && !MoveOnly(table)) action(); };
            menu.Items.Add(item);
        }
        if (row >= 0 && col >= 0)
        {
            table.Pick(row, col, false);
            UpdateElementCount();
            Add("在上方插入行", () => ChangeAxis(table, false, row, true));
            Add("在下方插入行", () => ChangeAxis(table, false, row + 1, true));
            Add("删除此行", () => ChangeAxis(table, false, row, false), table.Model.Cells.Length > 1);
            Separate();
            Add("在左侧插入列", () => ChangeAxis(table, true, col, true));
            Add("在右侧插入列", () => ChangeAxis(table, true, col + 1, true));
            Add("删除此列", () => ChangeAxis(table, true, col, false), table.Model.ColumnWidths.Length > 1);
            Separate();
        }
        Add("复制整张表格", () => CopyTable(table));
        menu.IsOpen = true;
    }

    private void CopyTable(TableElementView table)
    {
        CanvasClipboard.CopyTable(table.Model);
        TableNotice("表格已复制。在目标画布空白处单击，按 Ctrl+V 插入副本。");
    }

    private void TablePointer(TableElementView table, MouseButtonEventArgs e, Point position)
    {
        bool selected = Table == table;
        bool inside = selected && table.Inside;
        var p = e.GetPosition(table.Cells);
        var (row, col) = table.CellAt(p);
        if (!selected) SelectElement(table);
        if (MoveOnly(table)) StartDrag(MouseButton.Left, position);
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            table.Exit();
            BeginLink(table, position);
        }
        else if (selected && table.Corner(p, Camera.Matrix.M11) is { } corner)
        {
            table.Exit();
            StartDrag(MouseButton.Left, position);
            if (_drag != null)
            {
                BeginCorner(table, corner.left, corner.top, position);
                Viewport.Cursor = corner.left == corner.top ? Cursors.SizeNWSE : Cursors.SizeNESW;
            }
        }
        else if (selected && table.Divider(p, Camera.Matrix.M11) is { } divider)
        {
            table.Exit();
            StartDrag(MouseButton.Left, position);
            if (_drag != null)
            {
                var sizes = divider.column ? table.Model.ColumnWidths : table.Model.RowHeights;
                _divider = (divider.column, divider.index, sizes[divider.index], position);
                Viewport.Cursor = divider.column ? Cursors.SizeWE : Cursors.SizeNS;
            }
        }
        else if (row < 0 || col < 0)
        {
            table.Exit();
            StartDrag(MouseButton.Left, position);
        }
        else if (inside || e.ClickCount >= 2)
            table.Pick(row, col, e.ClickCount >= 2, p);
        UpdateElementCount();
    }

    private void BeginCorner(TableElementView table, bool left, bool top, Point start)
    {
        var model = table.Model;
        _corner = new CornerDrag(left, top, start, model.X, model.Y,
            left ? model.ColumnWidths[0] : model.ColumnWidths[^1],
            top ? model.RowHeights[0] : model.RowHeights[^1]);
    }

    private void ResizeCorner(TableElementView table, Point position)
    {
        if (_corner is not { } drag) return;
        var delta = (position - drag.Start) / Camera.Matrix.M11;
        var model = table.Model;
        table.Resize(true, drag.Left ? 0 : model.ColumnWidths.Length - 1,
            drag.Width + (drag.Left ? -delta.X : delta.X));
        table.Resize(false, drag.Top ? 0 : model.RowHeights.Length - 1,
            drag.Height + (drag.Top ? -delta.Y : delta.Y));
        // Use clamped dimensions so the opposite corner stays fixed at either limit.
        if (drag.Left) model.X = drag.X + drag.Width - model.ColumnWidths[0];
        if (drag.Top) model.Y = drag.Y + drag.Height - model.RowHeights[0];
        table.Place();
        UpdateTableTools();
    }

    private void ResizeAxis(TableElementView table, Point position)
    {
        if (_divider is not { } d) return;
        var delta = (position - d.start) / Camera.Matrix.M11;
        table.Resize(d.column, d.index, d.size + (d.column ? delta.X : delta.Y));
    }

    private void PasteCells(TableElementView table, string text, bool single = false)
    {
        table.CommitCell();
        int row = table.Row, col = table.Column;
        var before = table.Model.Copy();
        if (!table.Model.Paste(row, col, text, single, out bool changed))
        {
            TableNotice("无法粘贴，请检查行列、整体尺寸和每格 500 字符上限。");
            return;
        }
        if (!changed) return;
        table.Rebuild();
        table.Pick(row, col, false);
        Viewport.Focus();
        RecordTableChange(table.Model, before, "粘贴表格内容");
    }

    private bool TableKey(KeyEventArgs e)
    {
        if (_drag != null || _editor != null || RelationPanel.IsVisible || Camera.Matrix.M11 < TableInteractionScale)
            return false;
        var table = Table;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (table?.Inside != true)
        {
            if (ctrl && e.Key == Key.C && table != null) { CopyTable(table); return true; }
            if (ctrl && e.Key == Key.V && CanvasClipboard.TableCopy() is { } copy)
            {
                if (!e.IsRepeat)
                {
                    if (!Importing) ImageNotice.Visibility = Visibility.Collapsed;
                    PlaceTable(copy);
                }
                return true;
            }
            if (table != null && e.Key == Key.Enter) { table.Pick(0, 0, true); UpdateElementCount(); return true; }
            return false;
        }
        int row = table.Row, col = table.Column;
        bool editing = table.Editor != null;
        if (e.Key == Key.Escape)
        {
            if (editing) table.Pick(row, col, false);
            else table.Exit();
        }
        else if (e.Key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            int width = table.Model.ColumnWidths.Length;
            int count = table.Model.Cells.Length * width;
            int index = (row * width + col + (Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1) + count) % count;
            table.Pick(index / width, index % width, editing);
        }
        else if (ctrl && e.Key == Key.V)
        {
            try
            {
                if (!CanvasClipboard.ReadText(Clipboard.GetDataObject(), out var text, out bool single)) return true;
                if (editing && (single || !text.Contains('\t'))) return false;
                PasteCells(table, text, single);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { TableNotice("剪贴板不可用，请重试。"); }
            return true;
        }
        else if (editing) return false;
        else if (e.Key is Key.Enter or Key.F2) table.Pick(row, col, true);
        else if (e.Key is Key.Delete or Key.Back || (ctrl && e.Key is (Key.C or Key.X)))
        {
            if (ctrl && e.Key is (Key.C or Key.X))
            {
                if (table.Model.Cells[row][col].Length == 0) return true;
                try { Clipboard.SetDataObject(CanvasClipboard.CellData(table.Model.Cells[row][col]), true); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { TableNotice("剪贴板不可用，请重试。"); return true; }
                if (e.Key == Key.C) return true;
            }
            if (table.Model.Cells[row][col].Length == 0) return true;
            var model = table.Model;
            Page.ChangeText(model.Cells[row][col], "", value => model.Cells[row][col] = value, $"清空单元格 · 第 {row + 1} 行第 {col + 1} 列", model);
            model.Cells[row][col] = "";
            table.Pick(row, col, false);
        }
        else return false;
        if (table.Editor == null) Viewport.Focus();
        UpdateElementCount();
        return true;
    }
}
