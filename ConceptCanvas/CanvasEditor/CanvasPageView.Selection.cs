using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private Point? _boxOrigin;
    private readonly HashSet<Border> _boxedNodes = new();
    private readonly HashSet<CanvasEdgeView> _boxedLinks = new();

    private void BeginBox(Point position)
    {
        StartDrag(MouseButton.Left, position);
        if (_drag == MouseButton.Left) _boxOrigin = position;
    }

    private void ResizeBox(Point position)
    {
        if (_boxOrigin is not Point origin) return;
        var bounds = new Rect(origin, position);
        if (SelectionBox.Visibility != Visibility.Visible &&
            bounds.Width < SystemParameters.MinimumHorizontalDragDistance &&
            bounds.Height < SystemParameters.MinimumVerticalDragDistance) return;

        SelectionBox.Visibility = Visibility.Visible;
        Canvas.SetLeft(SelectionBox, bounds.Left);
        Canvas.SetTop(SelectionBox, bounds.Top);
        SelectionBox.Width = bounds.Width;
        SelectionBox.Height = bounds.Height;

        // The marquee is in viewport pixels. Hit-test against world coordinates.
        var area = Camera.Inverse!.TransformBounds(bounds);
        foreach (Border card in World.Children)
        {
            var center = new Point(Canvas.GetLeft(card) + card.ActualWidth / 2,
                                   Canvas.GetTop(card) + card.ActualHeight / 2);
            if (area.Contains(center))
            {
                if (_boxedNodes.Add(card))
                    card.SetResourceReference(Border.BorderBrushProperty, "Brush.TabHighlight");
            }
            else if (_boxedNodes.Remove(card))
                card.SetResourceReference(Border.BorderBrushProperty, "Brush.TabToggleBorder");
        }

        foreach (CanvasEdgeView link in Links.Children)
        {
            bool included = _boxedNodes.Contains(link.From) || _boxedNodes.Contains(link.To) ||
                            (link.IsVisible && area.Contains(link.LabelCenter));
            if (included)
            {
                if (_boxedLinks.Add(link)) link.Highlight(true);
            }
            else if (_boxedLinks.Remove(link)) link.Highlight(false);
        }
        UpdateNodeCount();
    }

    private void ClearBox()
    {
        foreach (var card in _boxedNodes)
            card.SetResourceReference(Border.BorderBrushProperty, "Brush.TabToggleBorder");
        foreach (var link in _boxedLinks) link.Highlight(false);
        _boxedNodes.Clear();
        _boxedLinks.Clear();
    }

    private void UpdateNodeCount()
    {
        int nodes = _boxedNodes.Count + (_selected == null ? 0 : 1);
        int edges = _boxedLinks.Count + (_edge == null ? 0 : 1);
        if (_selected != null)
            edges += Links.Children.OfType<CanvasEdgeView>().Count(v => v.From == _selected || v.To == _selected);
        bool selected = nodes + edges > 0 && _editor == null && RelationPanel.Visibility != Visibility.Visible;
        DeleteButton.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        CanvasTips.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
        CountLabel.Text = (selected, nodes, edges) switch
        {
            (false, _, _) => $"{World.Children.Count} 个节点   {Links.Children.Count} 条关系",
            (true, 0, _) => $"已选 {edges} 条关系",
            (true, _, 0) => $"已选 {nodes} 个节点",
            _ => $"已选 {nodes} 个节点   涉及 {edges} 条关系"
        };
        Hint.Visibility = World.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_drag != null && Mouse.LeftButton == MouseButtonState.Released) EndDrag();
        if (TryDeleteSelection()) Viewport.Focus();
    }

    internal bool TryDeleteSelection()
    {
        if (_editor != null || RelationPanel.IsVisible || _drag != null) return false;
        var cards = new HashSet<Border>(_boxedNodes);
        var links = new HashSet<CanvasEdgeView>(_boxedLinks);
        if (_selected != null) cards.Add(_selected);
        if (_edge != null) links.Add(_edge);
        if (cards.Count == 0 && links.Count == 0) return false;

        // Removing a node also removes every incident edge, including those outside the box.
        foreach (CanvasEdgeView link in Links.Children)
            if (cards.Contains(link.From) || cards.Contains(link.To)) links.Add(link);

        Page.RemoveSelection(cards.Select(c => (CanvasBlockItem)c.DataContext).ToHashSet(),
                             links.Select(v => v.Edge).ToHashSet());
        SelectNode(null);
        foreach (var link in links) Links.Children.Remove(link);
        foreach (var card in cards) World.Children.Remove(card);
        foreach (var source in links.Where(v => !cards.Contains(v.From) && !cards.Contains(v.To))
                                    .Select(v => v.From).Distinct())
            RefreshLinks(source);
        UpdateNodeCount();
        return true;
    }
}
