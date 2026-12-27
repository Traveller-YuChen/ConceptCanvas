using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private Point? _boxOrigin;
    private readonly HashSet<CanvasElementView> _boxedElements = new();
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
        foreach (CanvasElementView card in World.Children)
        {
            if (area.Contains(card.Center))
            {
                if (_boxedElements.Add(card))
                    card.Highlight(true);
            }
            else if (_boxedElements.Remove(card))
                card.Highlight(false);
        }

        foreach (CanvasEdgeView link in Links.Children)
        {
            bool included = _boxedElements.Contains(link.From) || _boxedElements.Contains(link.To) ||
                            (link.IsVisible && area.Contains(link.LabelCenter));
            if (included)
            {
                if (_boxedLinks.Add(link)) link.Highlight(true);
            }
            else if (_boxedLinks.Remove(link)) link.Highlight(false);
        }
        Details.ShowElement(null, _boxedElements.Count + _boxedLinks.Count > 0 ? "已框选元素或关系。" : null);
        UpdateElementCount();
    }

    private void ClearBox()
    {
        foreach (var card in _boxedElements)
            card.Highlight(false);
        foreach (var link in _boxedLinks) link.Highlight(false);
        _boxedElements.Clear();
        _boxedLinks.Clear();
    }

    private bool HasMoveOnlySelection => (_selected != null && MoveOnly(_selected)) || _boxedElements.Any(MoveOnly);

    private void UpdateElementCount()
    {
        int elements = _boxedElements.Count + (_selected == null ? 0 : 1);
        int edges = _boxedLinks.Count + (_edge == null ? 0 : 1);
        if (_selected != null)
            edges += Links.Children.OfType<CanvasEdgeView>().Count(v => v.From == _selected || v.To == _selected);
        bool selected = elements + edges > 0 && _editor == null && RelationPanel.Visibility != Visibility.Visible;
        UpdateTableTools();
        DeleteButton.Visibility = selected && Table?.Inside != true && !HasMoveOnlySelection ? Visibility.Visible : Visibility.Collapsed;
        CanvasTips.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
        CountLabel.Text = (selected, elements, edges) switch
        {
            (false, _, _) => $"{World.Children.Count} 个元素   {Links.Children.Count} 条关系",
            (true, 0, _) => $"已选 {edges} 条关系",
            (true, _, 0) => $"已选 {elements} 个元素",
            _ => $"已选 {elements} 个元素   涉及 {edges} 条关系"
        };
        if (selected && HasMoveOnlySelection) CountLabel.Text = "表格仅可移动，放大至 50% 后可操作";
        else if (Table != null) CountLabel.Text = Table.Inside ? "Tab 切格 · Esc 退出" : "拖外框移动 · 双击编辑 · 右键增删行列";
        Hint.Visibility = World.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_drag != null && Mouse.LeftButton == MouseButtonState.Released) EndDrag();
        if (TryDeleteSelection()) Viewport.Focus();
    }

    internal bool TryDeleteSelection()
    {
        if (Table?.Inside == true || _editor != null || RelationPanel.IsVisible || _drag != null || HasMoveOnlySelection) return false;
        var cards = new HashSet<CanvasElementView>(_boxedElements);
        var links = new HashSet<CanvasEdgeView>(_boxedLinks);
        if (_selected != null) cards.Add(_selected);
        if (_edge != null) links.Add(_edge);
        if (cards.Count == 0 && links.Count == 0) return false;

        // Removing an element also removes every incident edge, including those outside the box.
        foreach (CanvasEdgeView link in Links.Children)
            if (cards.Contains(link.From) || cards.Contains(link.To)) links.Add(link);

        Page.RemoveSelection(cards.Select(c => c.Element).ToHashSet(),
                             links.Select(v => v.Edge).ToHashSet());
        if (Details.CurrentConcept is { } current && cards.Any(card => ReferenceEquals(card.Element, current)))
            Details.ClearConcept();
        SelectElement(null);
        foreach (var link in links) Links.Children.Remove(link);
        foreach (var card in cards) World.Children.Remove(card);
        foreach (var source in links.Where(v => !cards.Contains(v.From) && !cards.Contains(v.To))
                                    .Select(v => v.From).Distinct())
            RefreshLinks(source);
        UpdateElementCount();
        return true;
    }
}
