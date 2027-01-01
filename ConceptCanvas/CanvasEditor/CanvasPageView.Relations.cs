using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private CanvasEdgeView? _edge;
    private CanvasElementView? _from;
    private CanvasElementView? _to;

    private void BeginLink(CanvasElementView source, Point position)
    {
        StartDrag(MouseButton.Left, position, trackGeometry: false);
        if (_drag == null) return;
        PreviewLine.X1 = source.Center.X;
        PreviewLine.Y1 = source.Center.Y;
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
        var target = HitElement(Viewport.InputHitTest(position) as DependencyObject);
        EndDrag();
        if (_selected == null || target?.Parent != World || target == _selected || MoveOnly(target) || MoveOnly(_selected)) return;
        OpenRelation(_selected, target);
    }

    private void SelectEdge(CanvasEdgeView? edge)
    {
        _edge?.Highlight(false);
        _edge = edge;
        _edge?.Highlight(true);
        if (edge != null)
        {
            Page.EndBodySession();
            Details.ShowElement(null, "当前选择的是连接关系。");
        }
        UpdateElementCount();
    }

    private void OpenRelation(CanvasElementView from, CanvasElementView to)
    {
        _from = from;
        _to = to;
        RelationHeading.Text = _edge == null ? "新建关系" : "编辑关系";
        SourceName.Text = from.Element.Caption;
        TargetName.Text = to.Element.Caption;
        RelationText.Text = _edge?.Edge.Label ?? "关联";
        RelationPanel.Visibility = Visibility.Visible;
        UpdateElementCount();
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
        UpdateElementCount();
        if (IsVisible) Viewport.Focus();
    }

    private void ConfirmRelation(object sender, RoutedEventArgs e)
    {
        string label = RelationText.Text.Trim();
        if (_from == null || _to == null || label.Length == 0) return;
        if (_edge == null)
        {
            var edge = Page.Connect(_from.Element, _to.Element, label);
            var view = new CanvasEdgeView(edge, _from, _to);
            Links.Children.Add(view);
            SelectElement(null);
            SelectEdge(view);
        }
        else
        {
            var edge = _edge.Edge;
            Page.ChangeText(edge.Label, label, value => edge.Label = value, $"修改关系 · {edge.Label} → {label}", edge.From, edge.To);
            edge.Label = label;
        }
        RefreshLinks(_from);
        UpdateElementCount();
        CloseRelation();
    }

    // Group both directions together so parallel and reverse edges stay distinct.
    private void RefreshLinks(CanvasElementView? card = null)
    {
        var groups = Links.Children.OfType<CanvasEdgeView>()
            .Where(v => card == null || v.From == card || v.To == card)
            .GroupBy(v => v.Edge.From.Key.CompareTo(v.Edge.To.Key) < 0 ? (v.From, v.To) : (v.To, v.From));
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
