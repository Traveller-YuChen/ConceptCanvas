using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace ConceptCanvas.CanvasEditor;

internal sealed class TableElementView : CanvasElementView
{
    internal CanvasTable Model => (CanvasTable)Element;
    internal readonly Grid Cells = new();
    internal int Row { get; private set; } = -1;
    internal int Column { get; private set; }
    internal bool Inside => Row >= 0;
    internal TextBox? Editor { get; private set; }
    internal event Action<int, int, string, string>? CellChanged;
    private Border Current => (Border)Cells.Children[Row * Model.ColumnWidths.Length + Column];

    internal TableElementView(CanvasTable table) : base(table)
    {
        Padding = new Thickness(10);
        CornerRadius = new CornerRadius(5);
        Child = Cells;
        Rebuild();
    }

    internal void Rebuild()
    {
        Exit();
        Cells.Children.Clear();
        Cells.ColumnDefinitions.Clear();
        Cells.RowDefinitions.Clear();
        foreach (double width in Model.ColumnWidths)
            Cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        foreach (double height in Model.RowHeights)
            Cells.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        for (int r = 0; r < Model.Cells.Length; r++)
        for (int c = 0; c < Model.ColumnWidths.Length; c++)
        {
            var cell = new Border { ClipToBounds = true, BorderThickness = new Thickness(
                c == 0 ? 1 : 0, r == 0 ? 1 : 0, 1, 1), Background = Brushes.Transparent };
            cell.SetResourceReference(BorderBrushProperty, "Brush.TabStripBorder");
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, c);
            Cells.Children.Add(cell);
            Display(cell, r, c);
        }
    }

    private void Display(Border cell, int r, int c)
    {
        cell.SetResourceReference(BackgroundProperty, r == 0 ? "Brush.ButtonHoverBackground" : "Brush.TopBarBackground");
        cell.Child = new TextBlock { Text = Model.Cells[r][c], Margin = new Thickness(6, 2, 6, 2),
            FontWeight = r == 0 ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
    }

    internal void Exit()
    {
        if (!Inside) return;
        var box = Editor;
        Editor = null;
        if (box != null)
        {
            string previous = Model.Cells[Row][Column];
            if (previous != box.Text)
            {
                Model.Cells[Row][Column] = box.Text;
                CellChanged?.Invoke(Row, Column, previous, box.Text);
            }
        }
        Display(Current, Row, Column);
        Row = -1;
    }

    internal void CommitCell()
    {
        if (Editor != null) Pick(Row, Column, false);
    }

    internal ContextMenu CreateMenu() => new()
    {
        PlacementTarget = this,
        Style = (Style)FindResource("TopBarMenuContextMenuStyle"),
        MinWidth = 150
    };

    internal MenuItem MenuAction(string label) => new()
    {
        Header = label,
        Style = (Style)FindResource("TopBarMenuItemStyle")
    };

    private ContextMenu EditingMenu(TextBox box)
    {
        var menu = CreateMenu();
        menu.PlacementTarget = box;
        void Add(string label, RoutedUICommand command)
        {
            var item = MenuAction(label);
            // Query clipboard commands only on explicit use, not on every WPF focus change.
            item.Click += (_, _) =>
            {
                try { if (command.CanExecute(null, box)) command.Execute(null, box); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                {
                    MessageBox.Show("剪贴板不可用，请稍后重试。", "表格");
                }
            };
            menu.Items.Add(item);
        }
        Add("撤销", ApplicationCommands.Undo);
        Add("剪切", ApplicationCommands.Cut);
        Add("复制", ApplicationCommands.Copy);
        Add("粘贴", ApplicationCommands.Paste);
        Add("全选", ApplicationCommands.SelectAll);
        return menu;
    }

    internal void Pick(int row, int column, bool edit, Point? pointer = null)
    {
        Exit();
        Row = row;
        Column = column;
        Current.SetResourceReference(BackgroundProperty, "Brush.TabToggleBorder");
        if (!edit) return;
        var box = new TextBox { Text = Model.Cells[row][column], MaxLength = 500,
            TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            FontWeight = row == 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Padding = new Thickness(5, 1, 5, 1), VerticalContentAlignment = VerticalAlignment.Center };
        box.SetResourceReference(StyleProperty, "TableCellEditor");
        box.ContextMenu = EditingMenu(box);
        DataObject.AddCopyingHandler(box, (_, e) =>
        {
            if (!e.IsDragDrop) CanvasClipboard.MarkCell(e.DataObject);
        });
        // Keep the draft and its native undo stack in the editor until focus leaves.
        box.LostKeyboardFocus += (_, _) =>
        {
            if (Editor == box && !box.ContextMenu.IsOpen) CommitCell();
        };
        Current.Child = Editor = box;
        box.Focus();
        box.CaretIndex = box.Text.Length;
        if (pointer is Point point)
        {
            box.UpdateLayout();
            int index = box.GetCharacterIndexFromPoint(Cells.TranslatePoint(point, box), true);
            if (index >= 0) box.CaretIndex = index;
        }
    }

    internal (int row, int column) CellAt(Point p)
    {
        static int Index(double[] lengths, double value)
        {
            if (value < 0) return -1;
            for (int n = 0; n < lengths.Length; n++)
                if ((value -= lengths[n]) < 0) return n;
            return -1;
        }
        return (Index(Model.RowHeights, p.Y), Index(Model.ColumnWidths, p.X));
    }

    internal (bool left, bool top)? Corner(Point p, double zoom)
    {
        double radius = 5 / zoom;
        bool left = Math.Abs(p.X) <= radius;
        bool top = Math.Abs(p.Y) <= radius;
        if (!left && Math.Abs(p.X - Cells.ActualWidth) > radius) return null;
        if (!top && Math.Abs(p.Y - Cells.ActualHeight) > radius) return null;
        return (left, top);
    }

    internal (bool column, int index)? Divider(Point p, double zoom)
    {
        double tolerance = 4 / zoom;
        static int Near(double[] lengths, double value, double tolerance)
        {
            for (int n = 0; n < lengths.Length; n++)
                if (Math.Abs(value -= lengths[n]) <= tolerance) return n;
            return -1;
        }
        int col = Near(Model.ColumnWidths, p.X, tolerance);
        if (col >= 0 && p.Y >= 0 && p.Y <= Cells.ActualHeight) return (true, col);
        int row = Near(Model.RowHeights, p.Y, tolerance);
        if (row >= 0 && p.X >= 0 && p.X <= Cells.ActualWidth) return (false, row);
        return null;
    }

    internal void Resize(bool column, int index, double length)
    {
        if (!Model.Resize(column, index, length)) return;
        if (column) Cells.ColumnDefinitions[index].Width = new GridLength(Model.ColumnWidths[index]);
        else Cells.RowDefinitions[index].Height = new GridLength(Model.RowHeights[index]);
    }
}
