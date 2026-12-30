using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private sealed record Geometry(double X, double Y, double Width, double Height,
        double[]? Columns, double[]? Rows)
    {
        internal static Geometry Read(CanvasElement item) => item switch
        {
            CanvasImage i => new(i.X, i.Y, i.Width, i.Height, null, null),
            CanvasTable t => new(t.X, t.Y, 0, 0, [.. t.ColumnWidths], [.. t.RowHeights]),
            _ => new(item.X, item.Y, 0, 0, null, null)
        };

        internal bool Matches(Geometry other) =>
            X == other.X && Y == other.Y && Width == other.Width && Height == other.Height &&
            (Columns == null || Columns.SequenceEqual(other.Columns!) && Rows!.SequenceEqual(other.Rows!));

        internal void Apply(CanvasElement item)
        {
            item.X = X;
            item.Y = Y;
            if (item is CanvasImage image) (image.Width, image.Height) = (Width, Height);
            if (item is CanvasTable table)
            {
                table.ColumnWidths = [.. Columns!];
                table.RowHeights = [.. Rows!];
            }
        }
    }

    private (CanvasElementView Card, Geometry Before)? _gesture;
    private Matrix _panStart;
    private bool _awaitingThreshold;

    private void RecordGeometry(CanvasElement item, Geometry before, bool wheel = false)
    {
        var after = Geometry.Read(item);
        if (!before.Matches(after))
            Page.Record(() => before.Apply(item), () => after.Apply(item),
                wheel || _resizing ? "缩放图片" : _divider != null || _corner != null ? "调整表格尺寸" :
                    item is CanvasBlockItem ? "移动概念" : "移动" + item.Caption, [item],
                wheel ? item : null, before, after);
    }

    private void RecordTableChange(CanvasTable table, CanvasTable before, string label)
    {
        var after = table.Copy();
        void Restore(CanvasTable source)
        {
            var copy = source.Copy();
            table.Cells = copy.Cells;
            table.RowHeights = copy.RowHeights;
            table.ColumnWidths = copy.ColumnWidths;
        }
        Page.Record(() => Restore(before), () => Restore(after), label, [table]);
    }

    internal bool CancelActiveGesture()
    {
        if (_drag == null) return false;

        if (_panning) ApplyCamera(_panStart);
        else if (_gesture is { } gesture)
        {
            gesture.Before.Apply(gesture.Card.Element);
            SyncCard(gesture.Card);
            RefreshLinks(gesture.Card);
            RefreshImages();
        }
        _gesture = null;
        EndDrag();
        UpdateElementCount();
        return true;
    }

    private static void SyncCard(CanvasElementView card)
    {
        card.Place();
        switch (card)
        {
            case ConceptNodeView node: node.ShowTitle(); break;
            case TableElementView table: table.Rebuild(); break;
            case ImageElementView image:
                image.Width = image.Model.Width;
                image.Height = image.Model.Height;
                image.ToolTip = "双击预览 · Ctrl + 滚轮调整图片大小";
                break;
        }
    }

    private void ShowHistoryEdges(IEnumerable<Rect> bounds)
    {
        HistoryEdges.BeginAnimation(OpacityProperty, null);
        HistoryEdges.Children.Clear();
        double scale = Camera.Matrix.M11;
        foreach (var rect in bounds)
        {
            if (rect.IsEmpty || !Camera.TransformBounds(rect).IntersectsWith(new Rect(Viewport.RenderSize))) continue;
            var line = new System.Windows.Shapes.Rectangle
            {
                Width = rect.Width + 8 / scale, Height = rect.Height + 8 / scale,
                StrokeThickness = 1.5 / scale, StrokeDashArray = new DoubleCollection { 4, 3 },
                RadiusX = 5, RadiusY = 5
            };
            line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.TabHighlight");
            System.Windows.Controls.Canvas.SetLeft(line, rect.Left - 4 / scale);
            System.Windows.Controls.Canvas.SetTop(line, rect.Top - 4 / scale);
            HistoryEdges.Children.Add(line);
        }
        if (HistoryEdges.Children.Count == 0) return;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(280))
            { BeginTime = TimeSpan.FromMilliseconds(1000) };
        fade.Completed += (_, _) => HistoryEdges.Children.Clear();
        HistoryEdges.BeginAnimation(OpacityProperty, fade);
    }

    private bool ConfirmBodyUndo(CanvasBlockItem node, int count) =>
        MessageBox.Show(Window.GetWindow(this), $"撤销「{node.Name}」本次正文编辑中的 {count} 步修改吗？\n可在正文输入框中逐步撤销。",
            "撤销正文编辑", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) == MessageBoxResult.OK;

    internal bool NavigateHistory(bool redo, CanvasBlockItem? local = null,
        Func<CanvasBlockItem, int, bool>? confirm = null)
    {
        if (_drag != null || Importing || _editor != null || Table?.Editor != null || RelationPanel.IsVisible) return false;
        var body = Page.HistoryNode(redo);
        var targets = local == null ? Page.HistoryTargets(redo).ToHashSet() : null;
        var oldBounds = targets == null ? null : World.Children.OfType<CanvasElementView>()
            .Where(c => targets.Contains(c.Element)).ToDictionary(c => c.Element, c => c.Bounds);
        bool singleStep = !redo && local == null && Host?.StepwiseBodyUndo == true;
        if (!Page.StepHistory(redo, local, confirm ?? ConfirmBodyUndo, out var caret, singleStep)) return false;
        if (body != null)
        {
            if (body == Details.CurrentConcept) Details.RefreshConcept(caret);
            if (oldBounds != null) ShowHistoryEdges(oldBounds.Values);
            return true;
        }
        SelectElement(null);
        if (Details.CurrentConcept is { } node && !Page.Elements.Contains(node)) Details.ClearConcept();
        else Details.RefreshConcept();
        var cards = World.Children.OfType<CanvasElementView>().ToDictionary(c => c.Element);
        var active = Page.Elements.ToHashSet();
        foreach (var card in cards.Values)
            if (!active.Contains(card.Element)) World.Children.Remove(card);
        for (int i = 0; i < Page.Elements.Count; i++)
        {
            var item = Page.Elements[i];
            if (cards.TryGetValue(item, out var existing)) SyncCard(existing);
            else
            {
                var card = AddCard(item);
                cards.Add(item, card);
                if (i != World.Children.Count - 1)
                {
                    World.Children.Remove(card);
                    World.Children.Insert(i, card);
                }
            }
        }
        Links.Children.Clear();
        World.UpdateLayout();
        foreach (var edge in Page.Edges)
            Links.Children.Add(new CanvasEdgeView(edge, cards[edge.From], cards[edge.To]));
        RefreshLinks();
        RefreshImages();
        UpdateElementCount();
        if (targets != null && oldBounds != null)
        {
            foreach (var target in targets)
                if (active.Contains(target)) oldBounds[target] = cards[target].Bounds;
            ShowHistoryEdges(oldBounds.Values);
        }
        Viewport.Focus();
        return true;
    }
}
