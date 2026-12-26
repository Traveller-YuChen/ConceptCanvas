using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private CanvasEdgeView? _edge;
    private Border? _from;
    private Border? _to;

    private void BeginLink(Border source, Point position)
    {
        StartDrag(MouseButton.Left, position);
        if (_drag == null) return;
        PreviewLine.X1 = Canvas.GetLeft(source) + source.ActualWidth / 2;
        PreviewLine.Y1 = Canvas.GetTop(source) + source.ActualHeight / 2;
        PreviewLine.Visibility = Visibility.Visible;
        PreviewLink(position);
    }

    private void PreviewLink(Point position)
    {
        var point = Camera.Inverse!.Transform(position);
        PreviewLine.X2 = point.X;
        PreviewLine.Y2 = point.Y;
    }

    private void DropLink(Point position)
    {
        var target = Viewport.InputHitTest(position) as Border;
        EndDrag();
        if (_selected == null || target?.Parent != World || target == _selected) return;
        OpenRelation(_selected, target);
    }

    private void SelectEdge(CanvasEdgeView? edge)
    {
        _edge?.Highlight(false);
        _edge = edge;
        _edge?.Highlight(true);
        UpdateNodeCount();
    }

    private void OpenRelation(Border from, Border to)
    {
        _from = from;
        _to = to;
        RelationHeading.Text = _edge == null ? "新建关系" : "编辑关系";
        SourceName.Text = ((CanvasBlockItem)from.DataContext).Name;
        TargetName.Text = ((CanvasBlockItem)to.DataContext).Name;
        RelationText.Text = _edge?.Edge.Label ?? "关联";
        RelationPanel.Visibility = Visibility.Visible;
        UpdateNodeCount();
        RelationText.Focus();
        RelationText.SelectAll();
    }

    private void PickPreset(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button button) return;
        RelationText.Text = (string)button.Content;
        RelationText.Focus();
        RelationText.SelectAll();
    }

    private void RelationTextChanged(object sender, TextChangedEventArgs e)
    {
        if (ApplyRelation == null) return;
        ApplyRelation.IsEnabled = !string.IsNullOrWhiteSpace(RelationText.Text);
        ApplyRelation.Opacity = ApplyRelation.IsEnabled ? 1 : 0.45;
    }

    private void RelationKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseRelation();
        else if (e.Key == Key.Enter && RelationText.IsKeyboardFocused) ConfirmRelation(sender, e);
        else return;
        e.Handled = true;
    }

    private void CancelRelation(object sender, RoutedEventArgs e) => CloseRelation();

    private void CloseRelation()
    {
        _from = _to = null;
        RelationPanel.Visibility = Visibility.Collapsed;
        UpdateNodeCount();
        if (IsVisible) Viewport.Focus();
    }

    private void ConfirmRelation(object sender, RoutedEventArgs e)
    {
        string label = RelationText.Text.Trim();
        if (_from == null || _to == null || label.Length == 0) return;
        if (_edge == null)
        {
            var edge = Page.Connect((CanvasBlockItem)_from.DataContext,
                (CanvasBlockItem)_to.DataContext, label);
            var view = new CanvasEdgeView(edge, _from, _to);
            Links.Children.Add(view);
            SelectNode(null);
            SelectEdge(view);
        }
        else
        {
            _edge.Edge.Label = label;
            Page.MarkChanged();
        }
        RefreshLinks(_from);
        UpdateNodeCount();
        CloseRelation();
    }

    // Group both directions together so parallel and reverse edges stay distinct.
    private void RefreshLinks(Border? card = null)
    {
        var groups = Links.Children.OfType<CanvasEdgeView>()
            .Where(v => card == null || v.From == card || v.To == card)
            .GroupBy(v => v.Edge.From.Id.CompareTo(v.Edge.To.Id) < 0 ? (v.From, v.To) : (v.To, v.From));
        foreach (var group in groups)
        {
            var edges = group.ToArray();
            for (int i = 0; i < edges.Length; i++)
            {
                var view = edges[i];
                double offset = (i - (edges.Length - 1) / 2.0) * 76;
                view.Draw(view.From == edges[0].From ? offset : -offset);
            }
        }
    }
}
